[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Position=0)][string]$GameDir, [switch]$WithAccStateSync)
$ErrorActionPreference = 'Stop'
function Test-StudioRoot($path) {
    return ($path -and (Test-Path -LiteralPath "$path\CharaStudio.exe" -PathType Leaf) -and
        (Test-Path -LiteralPath "$path\CharaStudio_Data\Managed\Assembly-CSharp.dll" -PathType Leaf))
}
if (!$GameDir) {
    for ($dir = Get-Item -LiteralPath $PSScriptRoot; $dir; $dir = $dir.Parent) {
        if (Test-StudioRoot $dir.FullName) { $GameDir = $dir.FullName; break }
    }
    if (!$GameDir) {
        Add-Type -AssemblyName System.Windows.Forms
        $picker = New-Object System.Windows.Forms.FolderBrowserDialog
        $picker.Description = 'Select KKS game folder containing CharaStudio.exe'
        $picker.ShowNewFolderButton = $false
        if ($picker.ShowDialog() -ne 'OK') { return }
        $GameDir = $picker.SelectedPath
    }
}
if (!(Test-StudioRoot $GameDir)) { throw 'Invalid KKS game folder.' }
$GameDir = (Get-Item -LiteralPath $GameDir).FullName
if (Get-Process -Name CharaStudio,KoikatsuSunshine -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and (Split-Path $_.Path) -eq $GameDir }) { throw 'Close the game before installing.' }
$backup = Join-Path $GameDir ('_backup\SCT-' + (Get-Date -Format yyyyMMdd-HHmmss-fff))
$plug = "$GameDir\BepInEx\plugins"
$existing = @{}
if (Test-Path -LiteralPath $plug) {
    Get-ChildItem -LiteralPath $plug -Filter *.dll -Recurse -File | ForEach-Object { $existing[$_.Name] = $_.FullName }
}
if ($WithAccStateSync -and ($existing.Keys -match 'ClothesLoadOption')) { throw 'ClothesLoadOption conflicts with AccStateSync.' }
$plan = @()
$optional = 0
foreach ($line in Get-Content -LiteralPath "$PSScriptRoot\payload.sha256") {
    if ($line -notmatch '^([0-9A-F]{64})  ((?:Optional\\)?BepInEx\\[\w.\\-]+|winhttp.dll|doorstop_config.ini)$' -or $line.Contains('..')) {
        throw "Invalid package entry $line"
    }
    $hash = $Matches[1]
    $rel = $Matches[2]
    $src = Join-Path $PSScriptRoot $rel
    if ($rel.StartsWith('Optional\')) {
        if (!$WithAccStateSync) { continue }
        $optional++
        $rel = $rel.Substring(9)
    }
    if ((Get-FileHash -LiteralPath $src).Hash -ne $hash) { throw "Damaged package file $rel" }
    $leaf = Split-Path $rel -Leaf
    $dest = Join-Path $GameDir $rel
    if ($rel.StartsWith('BepInEx\plugins\') -and $existing.ContainsKey($leaf)) {
        $dest = $existing[$leaf]
        $rel = $dest.Substring($GameDir.TrimEnd('\').Length+1)
    }
    if (Test-Path -LiteralPath $dest) {
        if ((Get-FileHash -LiteralPath $dest).Hash -eq $hash) { continue }
        if ($leaf -notin 'kk_scenecardfittingtoolkit.dll','export_watch.py') {
            Write-Warning "Keeping existing file (different version): $dest"
            continue
        }
    }
    $plan += [pscustomobject]@{Source=$src; Target=$dest; Relative=$rel}
}
if ($WithAccStateSync -and $optional -ne 2) { throw 'Missing optional plugins.' }
if (!$PSCmdlet.ShouldProcess($GameDir,"Install $($plan.Count) files")) { return }
foreach ($item in $plan) {
    if (Test-Path -LiteralPath $item.Target) {
        $saved = Join-Path $backup $item.Relative
        [IO.Directory]::CreateDirectory((Split-Path $saved)) | Out-Null
        Copy-Item -LiteralPath $item.Target -Destination $saved
        Write-Host "Backup: $saved"
    }
    [IO.Directory]::CreateDirectory((Split-Path $item.Target)) | Out-Null
    Copy-Item -LiteralPath $item.Source -Destination $item.Target -Force
}
Write-Host "Installed $($plan.Count) files in $GameDir"
