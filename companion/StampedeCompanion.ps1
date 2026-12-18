# Stampede Companion (Buffalo Studios)
# Run this once on the computer that runs Plex. It reads Plex's own library folders, shares them on your home
# network so Stampede on your other PC can send renamed files into them, and turns on Windows' network sharing.
# Run "Stampede Companion.cmd" (it asks Windows for permission, which sharing folders needs).

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$ErrorActionPreference = 'Stop'
$Tag = 'Shared by Stampede Companion'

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
    # [{Path; Library; Kind}] from the Plex server running on this PC. Empty when Plex can't be asked.
    $out = @()
    $token = Get-PlexToken
    $url = 'http://127.0.0.1:32400/library/sections'
    if ($token) { $url += "?X-Plex-Token=$token" }
    try {
        [xml]$xml = (Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 10).Content
    } catch {
        return $out
    }
    foreach ($d in $xml.MediaContainer.Directory) {
        $kind = switch ($d.type) { 'show' { 'TV' } 'movie' { 'Movies' } 'artist' { 'Music' } default { $d.type } }
        foreach ($loc in $d.Location) {
            if ($loc.path) { $out += [pscustomobject]@{ Path = $loc.path; Library = $d.title; Kind = $kind } }
        }
    }
    return $out | Sort-Object Path -Unique
}

function Get-ShareName([string]$path) {
    # N:\TV -> N-TV ; D:\ -> D-Drive ; keeps names short and safe for the network
    $p = $path.TrimEnd('\')
    $name = ($p -replace '^([A-Za-z]):\\?', '$1-') -replace '[\\/:*?"<>|\s]+', '-'
    if ($name -match '^[A-Za-z]-$') { $name = $name + 'Drive' }
    $name = $name.Trim('-')
    if ($name.Length -gt 70) { $name = $name.Substring(0, 70) }
    return $name
}

function Find-ExistingShare([string]$path) {
    # A share that already covers this folder (the folder itself, or its whole drive)
    $p = $path.TrimEnd('\')
    foreach ($s in Get-SmbShare -ErrorAction SilentlyContinue) {
        if ($s.Special) { continue }
        $sp = ($s.Path + '').TrimEnd('\')
        if (-not $sp) { continue }
        if ($p -ieq $sp -or $p.StartsWith($sp + '\', [StringComparison]::OrdinalIgnoreCase)) { return $s }
    }
    return $null
}

# ---------------------------------------------------------------- the steps
function Enable-Sharing([bool]$makePrivate, [System.Collections.Generic.List[string]]$log) {
    if ($makePrivate) {
        foreach ($c in Get-NetConnectionProfile) {
            if ($c.NetworkCategory -eq 'Public') {
                Set-NetConnectionProfile -InterfaceIndex $c.InterfaceIndex -NetworkCategory Private
                $log.Add("Set the network '$($c.Name)' to Private (home).")
            }
        }
    }
    # File and Printer Sharing; Network Discovery: only for Private (home) networks, never Public ones
    foreach ($group in '@FirewallAPI.dll,-28502', '@FirewallAPI.dll,-32752') {
        try {
            Get-NetFirewallRule -Group $group -ErrorAction Stop |
                Where-Object { $_.Profile.ToString() -match 'Private' -and $_.Profile.ToString() -notmatch 'Public|Any' } |
                Enable-NetFirewallRule
        } catch { }
    }
    try { Set-Service -Name fdPHost -StartupType Automatic; Start-Service fdPHost } catch { }
    try { Set-Service -Name FDResPub -StartupType Automatic; Start-Service FDResPub } catch { }
    $log.Add('Turned on File and Printer Sharing and Network Discovery in Windows Firewall, for Private (home) networks only.')
}

function Share-Folder([string]$path, [System.Collections.Generic.List[string]]$log) {
    if (-not (Test-Path -LiteralPath $path)) { $log.Add("Skipped $path : it isn't on this PC."); return }
    $have = Find-ExistingShare $path
    if ($have) {
        $log.Add("$path is already shared as \\$env:COMPUTERNAME\$($have.Name), so it was left as it is.")
    } else {
        $name = Get-ShareName $path
        $n = 2
        while (Get-SmbShare -Name $name -ErrorAction SilentlyContinue) { $name = (Get-ShareName $path) + "-$n"; $n++ }
        New-SmbShare -Name $name -Path $path -ChangeAccess 'Everyone' -Description $Tag | Out-Null
        $log.Add("Shared $path as \\$env:COMPUTERNAME\$name")
    }
    # Windows also checks the folder's own permissions: let signed-in users add and change files in it
    & icacls.exe "$path" /grant '*S-1-5-11:(OI)(CI)M' /C /Q | Out-Null      # inherited by what's inside
}

function Remove-StampedeShares([System.Collections.Generic.List[string]]$log) {
    foreach ($s in Get-SmbShare -ErrorAction SilentlyContinue | Where-Object { $_.Description -eq $Tag }) {
        Remove-SmbShare -Name $s.Name -Force
        $log.Add("Stopped sharing $($s.Path) (\\$env:COMPUTERNAME\$($s.Name)). Your files were not touched.")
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
$form.Size = New-Object Drawing.Size(760, 640)
$form.StartPosition = 'CenterScreen'
$form.BackColor = $bg
$form.ForeColor = $ink
$form.Font = New-Object Drawing.Font('Segoe UI', 10)

$title = New-Object Windows.Forms.Label
$title.Text = 'Let Stampede send files to this Plex computer'
$title.Font = New-Object Drawing.Font('Segoe UI Semibold', 15)
$title.ForeColor = $ink
$title.AutoSize = $true
$title.Location = New-Object Drawing.Point(20, 16)
$form.Controls.Add($title)

$sub = New-Object Windows.Forms.Label
$sub.Text = "These are the folders your Plex libraries use. Sharing them on your home network lets Stampede on your other PC put renamed files straight into the right show and season folder. Nothing else on this PC is shared, and no files are moved or changed."
$sub.ForeColor = $muted
$sub.Location = New-Object Drawing.Point(22, 52)
$sub.Size = New-Object Drawing.Size(700, 60)
$form.Controls.Add($sub)

$list = New-Object Windows.Forms.CheckedListBox
$list.Location = New-Object Drawing.Point(22, 116)
$list.Size = New-Object Drawing.Size(700, 230)
$list.BackColor = $panel
$list.ForeColor = $ink
$list.BorderStyle = 'None'
$list.CheckOnClick = $true
$form.Controls.Add($list)

$add = New-Object Windows.Forms.Button
$add.Text = 'Add another folder...'
$add.Location = New-Object Drawing.Point(22, 352)
$add.Size = New-Object Drawing.Size(180, 32)
$add.FlatStyle = 'Flat'
$add.ForeColor = $ink
$form.Controls.Add($add)

$private = New-Object Windows.Forms.CheckBox
$private.Text = 'Set this network to Private (home), so other PCs can see shared folders'
$private.Checked = $true
$private.ForeColor = $ink
$private.Location = New-Object Drawing.Point(24, 392)
$private.Size = New-Object Drawing.Size(700, 26)
$form.Controls.Add($private)

$out = New-Object Windows.Forms.TextBox
$out.Multiline = $true
$out.ReadOnly = $true
$out.ScrollBars = 'Vertical'
$out.BackColor = $panel
$out.ForeColor = $ink
$out.BorderStyle = 'None'
$out.Location = New-Object Drawing.Point(22, 424)
$out.Size = New-Object Drawing.Size(700, 110)
$form.Controls.Add($out)

$go = New-Object Windows.Forms.Button
$go.Text = 'Share these folders'
$go.Location = New-Object Drawing.Point(542, 548)
$go.Size = New-Object Drawing.Size(180, 38)
$go.FlatStyle = 'Flat'
$go.BackColor = $orange
$go.ForeColor = [Drawing.Color]::FromArgb(42, 18, 5)
$go.Font = New-Object Drawing.Font('Segoe UI Semibold', 10)
$form.Controls.Add($go)

$undo = New-Object Windows.Forms.Button
$undo.Text = 'Stop sharing (undo)'
$undo.Location = New-Object Drawing.Point(22, 548)
$undo.Size = New-Object Drawing.Size(180, 38)
$undo.FlatStyle = 'Flat'
$undo.ForeColor = $ink
$form.Controls.Add($undo)

function Say([string]$text) { $out.AppendText($text + "`r`n") }

# fill the list from Plex
$folders = @(Get-PlexFolders)
if ($folders.Count -eq 0) {
    Say "Couldn't ask Plex for its library folders (is Plex running on this PC?). Use 'Add another folder...' to add your TV and Movies folders."
} else {
    foreach ($f in $folders) {
        $where = if (Find-ExistingShare $f.Path) { '   (already shared)' } else { '' }
        [void]$list.Items.Add("$($f.Path)   -   $($f.Kind): $($f.Library)$where", $true)
    }
    Say "Found $($folders.Count) library folders in Plex. Untick any you don't want shared."
}
if (-not (Test-Admin)) {
    Say 'This window needs to be opened with "Stampede Companion.cmd" (it asks Windows for permission). Sharing folders needs it.'
    $go.Enabled = $false
    $undo.Enabled = $false
}

$add.Add_Click({
    $dlg = New-Object Windows.Forms.FolderBrowserDialog
    $dlg.Description = 'A library folder to share (for example N:\TV)'
    if ($dlg.ShowDialog() -eq 'OK') { [void]$list.Items.Add("$($dlg.SelectedPath)   -   added by you", $true) }
})

$go.Add_Click({
    $go.Enabled = $false
    $form.Cursor = 'WaitCursor'
    $log = New-Object 'System.Collections.Generic.List[string]'
    try {
        Enable-Sharing $private.Checked $log
        foreach ($item in $list.CheckedItems) {
            $path = ($item -split '   -   ')[0].Trim()
            try { Share-Folder $path $log } catch { $log.Add("Couldn't share $path : $($_.Exception.Message)") }
        }
        $who = [Security.Principal.WindowsIdentity]::GetCurrent().Name
        $log.Add('')
        $log.Add("Done. On your other PC: open File Explorer and go to \\$env:COMPUTERNAME (or this PC's IP address).")
        $log.Add("If it asks you to sign in, use this PC's account ($who) and its password, and tick Remember my credentials.")
        $log.Add('Then in Stampede: Transfer > Find them automatically.')
    } catch {
        $log.Add("Something went wrong: $($_.Exception.Message)")
    }
    foreach ($l in $log) { Say $l }
    $form.Cursor = 'Default'
    $go.Enabled = $true
})

$undo.Add_Click({
    $log = New-Object 'System.Collections.Generic.List[string]'
    Remove-StampedeShares $log
    if ($log.Count -eq 0) { $log.Add('Nothing to undo: Stampede Companion has not shared any folders.') }
    foreach ($l in $log) { Say $l }
})

[void]$form.ShowDialog()
