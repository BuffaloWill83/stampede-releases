# Stampede Companion (Buffalo Studios)
# Run this once on the computer that runs Plex, with "Stampede Companion.cmd" (it asks Windows for permission,
# which sharing folders needs). It lets Stampede on your other PC send renamed files straight into the right
# show and season folders.
#
# Two ways to share:
#  - Only while Stampede is sending files (recommended): a small helper starts with Windows and keeps your
#    folders unshared. Stampede, paired with the code shown here, asks it to share them for a transfer; when
#    it's done (or after 30 minutes with nothing sent) the shares are removed and the firewall is set back.
#  - Always shared: the folders stay shared until you press Remove.

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$ErrorActionPreference = 'Stop'
$Home_ = Join-Path $env:ProgramData 'StampedeCompanion'
$TaskName = 'Stampede Companion'
$Port = 32470
$TagAlways = 'Shared by Stampede Companion'
$TagOpen = 'Opened by Stampede Companion'
$Groups = @('@FirewallAPI.dll,-28502', '@FirewallAPI.dll,-32752')   # File and Printer Sharing; Network Discovery

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    return (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# ---------------------------------------------------------------- Plex's library folders
function Get-PlexToken {
    foreach ($key in 'HKCU:\Software\Plex, Inc.\Plex Media Server', 'HKLM:\Software\Plex, Inc.\Plex Media Server') {
        try {
            $t = (Get-ItemProperty -Path $key -Name PlexOnlineToken -ErrorAction Stop).PlexOnlineToken
            if ($t) { return $t }
        } catch { }
    }
    return $null
}

function Get-PlexFolders {
    $out = @()
    $token = Get-PlexToken
    $url = 'http://127.0.0.1:32400/library/sections'
    if ($token) { $url += "?X-Plex-Token=$token" }
    try { [xml]$xml = (Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 10).Content } catch { return $out }
    foreach ($d in $xml.MediaContainer.Directory) {
        $kind = switch ($d.type) { 'show' { 'TV' } 'movie' { 'Movies' } 'artist' { 'Music' } default { $d.type } }
        foreach ($loc in $d.Location) {
            if ($loc.path) { $out += [pscustomobject]@{ Path = $loc.path; Library = $d.title; Kind = $kind } }
        }
    }
    return $out | Sort-Object Path -Unique
}

function Share-Name([string]$path) {
    $p = $path.TrimEnd('\')
    $name = ($p -replace '^([A-Za-z]):\\?', '$1-') -replace '[\\/:*?"<>|\s]+', '-'
    if ($name -match '^[A-Za-z]-$') { $name = $name + 'Drive' }
    return $name.Trim('-')
}

function Find-ExistingShare([string]$path) {
    $p = $path.TrimEnd('\')
    foreach ($s in Get-SmbShare -ErrorAction SilentlyContinue) {
        if ($s.Special -or $s.Description -eq $TagOpen) { continue }
        $sp = ($s.Path + '').TrimEnd('\')
        if ($sp -and ($p -ieq $sp -or $p.StartsWith($sp + '\', [StringComparison]::OrdinalIgnoreCase))) { return $s }
    }
    return $null
}

function New-Code {
    $chars = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $bytes = New-Object byte[] 8
    $rng.GetBytes($bytes)
    $c = -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
    return $c.Substring(0, 4) + '-' + $c.Substring(4, 4)
}

function Set-Private([System.Collections.Generic.List[string]]$log) {
    foreach ($c in Get-NetConnectionProfile) {
        if ($c.NetworkCategory -eq 'Public') {
            Set-NetConnectionProfile -InterfaceIndex $c.InterfaceIndex -NetworkCategory Private
            $log.Add("Set the network '$($c.Name)' to Private (home).")
        }
    }
}

function Open-Firewall-Private {
    foreach ($g in $Groups) {
        try {
            Get-NetFirewallRule -Group $g -ErrorAction Stop |
                Where-Object { $_.Profile.ToString() -match 'Private' -and $_.Profile.ToString() -notmatch 'Public|Any' } |
                Enable-NetFirewallRule
        } catch { }
    }
}

# ---------------------------------------------------------------- setting up / removing
function Install-OnDemand([string[]]$folders, [System.Collections.Generic.List[string]]$log) {
    Remove-Always $log | Out-Null                                  # switching from "always": unshare those first
    New-Item -ItemType Directory -Force -Path $Home_ | Out-Null
    # only administrators and Windows itself can read the settings (they hold the pairing code)
    & icacls.exe "$Home_" /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' /Q | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CompanionAgent.ps1') -Destination (Join-Path $Home_ 'CompanionAgent.ps1') -Force
    $cfgFile = Join-Path $Home_ 'config.json'
    $code = $null
    if (Test-Path -LiteralPath $cfgFile) { try { $code = (Get-Content -LiteralPath $cfgFile -Raw | ConvertFrom-Json).code } catch { } }
    if (-not $code) { $code = New-Code }
    @{ folders = $folders; code = $code; port = $Port; idle_minutes = 30 } | ConvertTo-Json | Set-Content -LiteralPath $cfgFile
    # the helper's own door: this one port, home networks only
    Get-NetFirewallRule -DisplayName $TaskName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    New-NetFirewallRule -DisplayName $TaskName -Direction Inbound -Protocol TCP -LocalPort $Port -Profile Private `
        -Action Allow -Description 'Lets Stampede on your other PC ask for the library folders to be shared' | Out-Null
    # start with Windows, quietly, and come back if it ever stops
    $agent = Join-Path $Home_ 'CompanionAgent.ps1'
    $act = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$agent`""
    $trg = New-ScheduledTaskTrigger -AtStartup
    $set = New-ScheduledTaskSettingsSet -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries
    $who = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
    Register-ScheduledTask -TaskName $TaskName -Action $act -Trigger $trg -Settings $set -Principal $who `
        -Description 'Stampede Companion (Buffalo Studios): shares your Plex library folders only while Stampede sends files' | Out-Null
    Start-ScheduledTask -TaskName $TaskName
    $log.Add("Installed the helper. Your folders are NOT shared now; they open only while Stampede sends files.")
    return $code
}

function Remove-Always([System.Collections.Generic.List[string]]$log) {
    $n = 0
    foreach ($s in Get-SmbShare -ErrorAction SilentlyContinue | Where-Object { $_.Description -eq $TagAlways -or $_.Description -eq 'Shared by Stampede setup' }) {
        Remove-SmbShare -Name $s.Name -Force
        $log.Add("Stopped sharing $($s.Path).")
        $n++
    }
    return $n
}

function Remove-OnDemand([System.Collections.Generic.List[string]]$log) {
    $had = $false
    if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
        Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
        $had = $true
    }
    Get-NetFirewallRule -DisplayName $TaskName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    $state = Join-Path $Home_ 'open-state.json'
    if (Test-Path -LiteralPath $state) {                           # it was mid-transfer: set things back
        $st = Get-Content -LiteralPath $state -Raw | ConvertFrom-Json
        foreach ($r in $st.rules) { try { Set-NetFirewallRule -Name $r.Name -Enabled $r.Enabled } catch { } }
    }
    Get-SmbShare -ErrorAction SilentlyContinue | Where-Object { $_.Description -eq $TagOpen } |
        ForEach-Object { Remove-SmbShare -Name $_.Name -Force }
    if (Test-Path -LiteralPath $Home_) { Remove-Item -LiteralPath $Home_ -Recurse -Force; $had = $true }
    if ($had) { $log.Add('Removed the helper. Nothing of Stampede Companion is left running.') }
}

function Share-Always([string[]]$folders, [System.Collections.Generic.List[string]]$log) {
    Remove-OnDemand $log
    Open-Firewall-Private
    foreach ($path in $folders) {
        if (-not (Test-Path -LiteralPath $path)) { $log.Add("Skipped $path : it isn't on this PC."); continue }
        $have = Find-ExistingShare $path
        if ($have) { $log.Add("$path is already shared as \\$env:COMPUTERNAME\$($have.Name), so it was left as it is."); continue }
        $name = Share-Name $path
        $n = 2
        while (Get-SmbShare -Name $name -ErrorAction SilentlyContinue) { $name = (Share-Name $path) + "-$n"; $n++ }
        New-SmbShare -Name $name -Path $path -ChangeAccess 'Everyone' -Description $TagAlways | Out-Null
        $log.Add("Shared $path as \\$env:COMPUTERNAME\$name")
    }
}

# ---------------------------------------------------------------- window
$orange = [Drawing.Color]::FromArgb(242, 107, 29)
$ink = [Drawing.Color]::FromArgb(245, 239, 230)
$muted = [Drawing.Color]::FromArgb(168, 158, 147)
$bg = [Drawing.Color]::FromArgb(26, 20, 22)
$panel = [Drawing.Color]::FromArgb(40, 32, 33)

$form = New-Object Windows.Forms.Form
$form.Text = 'Stampede Companion - Buffalo Studios'
$form.Size = New-Object Drawing.Size(780, 720)
$form.StartPosition = 'CenterScreen'
$form.BackColor = $bg
$form.ForeColor = $ink
$form.Font = New-Object Drawing.Font('Segoe UI', 10)

function Add-Label([string]$text, [int]$x, [int]$y, [int]$w, [int]$h, $color, $font) {
    $l = New-Object Windows.Forms.Label
    $l.Text = $text
    $l.ForeColor = $color
    $l.Location = New-Object Drawing.Point($x, $y)
    $l.Size = New-Object Drawing.Size($w, $h)
    if ($font) { $l.Font = $font }
    $form.Controls.Add($l)
    return $l
}

[void](Add-Label 'Let Stampede send files to this Plex computer' 20 14 720 32 $ink (New-Object Drawing.Font('Segoe UI Semibold', 15)))
[void](Add-Label "Your Plex library folders are below. Stampede on your other PC can put renamed files straight into the right show and season folder. No files are moved or changed here." 22 50 720 44 $muted $null)

$list = New-Object Windows.Forms.CheckedListBox
$list.Location = New-Object Drawing.Point(22, 98)
$list.Size = New-Object Drawing.Size(720, 190)
$list.BackColor = $panel
$list.ForeColor = $ink
$list.BorderStyle = 'None'
$list.CheckOnClick = $true
$form.Controls.Add($list)

$add = New-Object Windows.Forms.Button
$add.Text = 'Add another folder...'
$add.Location = New-Object Drawing.Point(22, 294)
$add.Size = New-Object Drawing.Size(180, 30)
$add.FlatStyle = 'Flat'
$form.Controls.Add($add)

$onDemand = New-Object Windows.Forms.RadioButton
$onDemand.Text = 'Only while Stampede is sending files (recommended): shared for the transfer, then set back'
$onDemand.Checked = $true
$onDemand.Location = New-Object Drawing.Point(24, 334)
$onDemand.Size = New-Object Drawing.Size(720, 24)
$form.Controls.Add($onDemand)
$always = New-Object Windows.Forms.RadioButton
$always.Text = 'Always shared, until I press Remove'
$always.Location = New-Object Drawing.Point(24, 360)
$always.Size = New-Object Drawing.Size(720, 24)
$form.Controls.Add($always)
$private = New-Object Windows.Forms.CheckBox
$private.Text = 'Set this network to Private (home), so your other PC can reach it'
$private.Checked = $true
$private.Location = New-Object Drawing.Point(24, 390)
$private.Size = New-Object Drawing.Size(720, 24)
$form.Controls.Add($private)

$codeLabel = Add-Label '' 22 420 720 40 $orange (New-Object Drawing.Font('Segoe UI Semibold', 16))

$out = New-Object Windows.Forms.TextBox
$out.Multiline = $true
$out.ReadOnly = $true
$out.ScrollBars = 'Vertical'
$out.BackColor = $panel
$out.ForeColor = $ink
$out.BorderStyle = 'None'
$out.Location = New-Object Drawing.Point(22, 464)
$out.Size = New-Object Drawing.Size(720, 140)
$form.Controls.Add($out)

$go = New-Object Windows.Forms.Button
$go.Text = 'Set up'
$go.Location = New-Object Drawing.Point(562, 620)
$go.Size = New-Object Drawing.Size(180, 38)
$go.FlatStyle = 'Flat'
$go.BackColor = $orange
$go.ForeColor = [Drawing.Color]::FromArgb(42, 18, 5)
$go.Font = New-Object Drawing.Font('Segoe UI Semibold', 10)
$form.Controls.Add($go)

$undo = New-Object Windows.Forms.Button
$undo.Text = 'Remove Stampede Companion'
$undo.Location = New-Object Drawing.Point(22, 620)
$undo.Size = New-Object Drawing.Size(220, 38)
$undo.FlatStyle = 'Flat'
$form.Controls.Add($undo)

function Say([string]$text) { $out.AppendText($text + "`r`n") }
function Show-Code([string]$code) {
    $codeLabel.Text = "Pairing code:  $code     (type it into Stampede once: Transfer > Pair)"
}

# what's here already
$folders = @(Get-PlexFolders)
$saved = $null
try { $saved = Get-Content -LiteralPath (Join-Path $Home_ 'config.json') -Raw | ConvertFrom-Json } catch { }
if ($folders.Count -eq 0) {
    Say "Couldn't ask Plex for its library folders (is Plex running on this PC?). Use 'Add another folder...' to add your TV and Movies folders."
} else {
    foreach ($f in $folders) {
        $on = (-not $saved) -or ($saved.folders -contains $f.Path)
        [void]$list.Items.Add("$($f.Path)   -   $($f.Kind): $($f.Library)", $on)
    }
    Say "Found $($folders.Count) library folders in Plex. Untick any you don't want Stampede to use."
}
if ($saved) {
    Show-Code $saved.code
    Say 'Stampede Companion is already set up here. Change the folders and press Set up to update it.'
}
if (-not (Test-Admin)) {
    Say 'Open this with "Stampede Companion.cmd" (it asks Windows for permission). Sharing folders needs it.'
    $go.Enabled = $false
    $undo.Enabled = $false
}

$add.Add_Click({
    $dlg = New-Object Windows.Forms.FolderBrowserDialog
    $dlg.Description = 'A library folder Stampede may use (for example N:\TV)'
    if ($dlg.ShowDialog() -eq 'OK') { [void]$list.Items.Add("$($dlg.SelectedPath)   -   added by you", $true) }
})

$go.Add_Click({
    $go.Enabled = $false
    $form.Cursor = 'WaitCursor'
    $log = New-Object 'System.Collections.Generic.List[string]'
    try {
        $chosen = @($list.CheckedItems | ForEach-Object { ($_ -split '   -   ')[0].Trim() })
        if ($private.Checked) { Set-Private $log }
        if ($onDemand.Checked) {
            $code = Install-OnDemand $chosen $log
            Show-Code $code
            $log.Add("In Stampede on your other PC: Transfer > Pair, and type $code")
            $log.Add('The first time a transfer starts, Windows may ask you to sign in to this PC: use this PC''s account and tick Remember my credentials.')
        } else {
            Share-Always $chosen $log
            $codeLabel.Text = ''
            $log.Add("Done. In Stampede: Transfer > Find them automatically.")
        }
    } catch {
        $log.Add("Something went wrong: $($_.Exception.Message)")
    }
    foreach ($l in $log) { Say $l }
    $form.Cursor = 'Default'
    $go.Enabled = $true
})

$undo.Add_Click({
    $log = New-Object 'System.Collections.Generic.List[string]'
    Remove-OnDemand $log
    [void](Remove-Always $log)
    $codeLabel.Text = ''
    if ($log.Count -eq 0) { $log.Add('Nothing to remove: Stampede Companion is not set up on this PC.') }
    foreach ($l in $log) { Say $l }
})

[void]$form.ShowDialog()
