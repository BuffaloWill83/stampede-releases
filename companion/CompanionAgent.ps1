# Stampede Companion agent (Buffalo Studios)
# Runs quietly on the Plex computer (a startup task set up by Stampede Companion). Your library folders stay
# unshared until Stampede, paired with your code, asks to send files. Then it shares them, and when Stampede is
# done (or after 30 minutes with nothing sent) it removes those shares and puts Windows' firewall back exactly
# as it was before.
#
#   GET  /stampede/hello      -> who this is (no code needed, nothing private)
#   POST /stampede/open       -> share the folders (needs the pairing code)
#   POST /stampede/keepalive  -> still sending: keep them open
#   POST /stampede/close      -> done: unshare and restore

$ErrorActionPreference = 'Stop'
$Home_ = Join-Path $env:ProgramData 'StampedeCompanion'
$ConfigFile = Join-Path $Home_ 'config.json'
$StateFile = Join-Path $Home_ 'open-state.json'
$LogFile = Join-Path $Home_ 'companion.log'
$Tag = 'Opened by Stampede Companion'
$Groups = @('@FirewallAPI.dll,-28502', '@FirewallAPI.dll,-32752')   # File and Printer Sharing; Network Discovery
$Version = '2.0'

function Log([string]$m) {
    try { Add-Content -LiteralPath $LogFile -Value ("{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $m) } catch { }
}

function Load-Config { return Get-Content -LiteralPath $ConfigFile -Raw | ConvertFrom-Json }

function Share-Name([string]$path) {
    $p = $path.TrimEnd('\')
    $name = ($p -replace '^([A-Za-z]):\\?', '$1-') -replace '[\\/:*?"<>|\s]+', '-'
    if ($name -match '^[A-Za-z]-$') { $name = $name + 'Drive' }
    return $name.Trim('-')
}

function Is-Open { return Test-Path -LiteralPath $StateFile }

function Open-Shares {
    $cfg = Load-Config
    if (Is-Open) { return }
    # remember exactly how things are now, so close puts them back
    $rules = @()
    foreach ($g in $Groups) {
        try {
            $rules += Get-NetFirewallRule -Group $g -ErrorAction Stop | Select-Object Name, @{n = 'Enabled'; e = { [string]$_.Enabled } }
        } catch { }
    }
    $made = @()
    foreach ($path in $cfg.folders) {
        if (-not (Test-Path -LiteralPath $path)) { Log "skip $path (not found)"; continue }
        $p = $path.TrimEnd('\')
        $covered = Get-SmbShare -ErrorAction SilentlyContinue | Where-Object {
            -not $_.Special -and $_.Path -and ($p -ieq $_.Path.TrimEnd('\') -or $p.StartsWith($_.Path.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) }
        if ($covered) { continue }                                  # already shared by you: leave it alone
        $name = Share-Name $path
        $n = 2
        while (Get-SmbShare -Name $name -ErrorAction SilentlyContinue) { $name = (Share-Name $path) + "-$n"; $n++ }
        New-SmbShare -Name $name -Path $path -ChangeAccess 'Everyone' -Description $Tag | Out-Null
        $made += $name
        Log "shared $path as $name"
    }
    @{ rules = $rules; shares = $made; opened = (Get-Date).ToString('o') } | ConvertTo-Json -Depth 4 |
        Set-Content -LiteralPath $StateFile
    foreach ($g in $Groups) {                                       # Private (home) networks only
        try {
            Get-NetFirewallRule -Group $g -ErrorAction Stop |
                Where-Object { $_.Profile.ToString() -match 'Private' -and $_.Profile.ToString() -notmatch 'Public|Any' } |
                Enable-NetFirewallRule
        } catch { }
    }
    Log 'opened'
}

function Close-Shares {
    if (-not (Is-Open)) {
        # also tidy any share of ours left behind (for example after a power cut)
        Get-SmbShare -ErrorAction SilentlyContinue | Where-Object { $_.Description -eq $Tag } |
            ForEach-Object { Remove-SmbShare -Name $_.Name -Force }
        return
    }
    $state = Get-Content -LiteralPath $StateFile -Raw | ConvertFrom-Json
    foreach ($s in Get-SmbShare -ErrorAction SilentlyContinue | Where-Object { $_.Description -eq $Tag }) {
        Remove-SmbShare -Name $s.Name -Force
        Log "unshared $($s.Name)"
    }
    foreach ($r in $state.rules) {                                  # firewall exactly as it was
        try { Set-NetFirewallRule -Name $r.Name -Enabled $r.Enabled } catch { }
    }
    Remove-Item -LiteralPath $StateFile -Force
    Log 'closed, everything set back'
}

function Private-Address([string]$ip) {
    $ip = $ip -replace '^::ffff:', ''
    return $ip -match '^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.|127\.|::1$|fe80:)'
}

function Reply($ctx, [int]$code, $obj) {
    $bytes = [Text.Encoding]::UTF8.GetBytes(($obj | ConvertTo-Json -Depth 4 -Compress))
    $ctx.Response.StatusCode = $code
    $ctx.Response.ContentType = 'application/json'
    $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
    $ctx.Response.Close()
}

function Same-Code([string]$a, [string]$b) {
    if (-not $a -or -not $b -or $a.Length -ne $b.Length) { return $false }
    $diff = 0
    for ($i = 0; $i -lt $a.Length; $i++) { $diff = $diff -bor ([int][char]$a[$i] -bxor [int][char]$b[$i]) }
    return $diff -eq 0
}

# ---------------------------------------------------------------- run
Close-Shares                                                        # never start up with shares left open
$cfg = Load-Config
$idle = [TimeSpan]::FromMinutes([double]($cfg.idle_minutes))
if ($idle.TotalMinutes -le 0) { $idle = [TimeSpan]::FromMinutes(30) }
$listener = New-Object Net.HttpListener
$listener.Prefixes.Add("http://+:$($cfg.port)/stampede/")
$listener.Start()
Log "listening on port $($cfg.port)"
$lastUse = Get-Date
$failures = @{}

while ($true) {
    $task = $listener.GetContextAsync()
    while (-not $task.Wait(5000)) {
        if ((Is-Open) -and ((Get-Date) - $lastUse) -gt $idle) {
            Log 'nothing sent for a while'
            Close-Shares
        }
    }
    $ctx = $task.Result
    try {
        $ip = $ctx.Request.RemoteEndPoint.Address.ToString()
        if (-not (Private-Address $ip)) { Reply $ctx 403 @{ error = 'home network only' }; continue }
        $what = $ctx.Request.Url.AbsolutePath.TrimEnd('/').Split('/')[-1]
        if ($what -eq 'hello') {
            Reply $ctx 200 @{ app = 'Stampede Companion'; version = $Version; computer = $env:COMPUTERNAME; open = (Is-Open) }
            continue
        }
        if ($ctx.Request.HttpMethod -ne 'POST') { Reply $ctx 405 @{ error = 'POST only' }; continue }
        # a few wrong codes from one address and it has to wait a minute
        $f = $failures[$ip]
        if ($f -and $f.count -ge 5 -and ((Get-Date) - $f.at).TotalSeconds -lt 60) { Reply $ctx 429 @{ error = 'wait a minute' }; continue }
        $cfg = Load-Config
        if (-not (Same-Code ($ctx.Request.Headers['X-Stampede-Code'] + '').ToUpper() ($cfg.code + '').ToUpper())) {
            $failures[$ip] = @{ count = ($(if ($f) { $f.count } else { 0 }) + 1); at = Get-Date }
            Log "wrong code from $ip"
            Reply $ctx 401 @{ error = 'wrong pairing code' }
            continue
        }
        $failures.Remove($ip)
        $lastUse = Get-Date
        switch ($what) {
            'open' { Open-Shares; Reply $ctx 200 @{ open = $true; computer = $env:COMPUTERNAME; minutes = $idle.TotalMinutes } }
            'keepalive' { if (-not (Is-Open)) { Open-Shares }; Reply $ctx 200 @{ open = $true } }
            'close' { Close-Shares; Reply $ctx 200 @{ open = $false } }
            default { Reply $ctx 404 @{ error = 'unknown' } }
        }
    } catch {
        Log "error: $($_.Exception.Message)"
        try { Reply $ctx 500 @{ error = $_.Exception.Message } } catch { }
    }
}
