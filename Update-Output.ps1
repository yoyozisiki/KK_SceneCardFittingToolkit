param([Parameter(Mandatory)][string]$PluginDir)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PluginDir '..\..'))
$manifest = Join-Path $root 'payload.sha256'
$zip = Join-Path $root 'SceneCardFittingToolkit.zip'

# Only refresh files produced by this build. Keep third-party checksums intact.
$files = @(
    'BepInEx\plugins\kk_scenecardfittingtoolkit.dll'
    'BepInEx\plugins\kk_scenecardfittingtoolkit_watch\config.json'
    'BepInEx\plugins\kk_scenecardfittingtoolkit_watch\export_watch.py'
)
if (Test-Path -LiteralPath $manifest) {
    $lines = @(Get-Content -LiteralPath $manifest)
    foreach ($file in $files) {
        $hash = (Get-FileHash -LiteralPath (Join-Path $root $file) -Algorithm SHA256).Hash
        $lines = @($lines | Where-Object { !$_.EndsWith("  $file", [StringComparison]::OrdinalIgnoreCase) })
        $lines += "$hash  $file"
    }
    $lines | Set-Content -LiteralPath $manifest -Encoding ASCII
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$temp = "$zip.$([guid]::NewGuid()).tmp"
$dll = Join-Path $PluginDir 'kk_scenecardfittingtoolkit.dll'
try {
    $archive = [IO.Compression.ZipFile]::Open($temp, 'Create')
    try {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive, $dll, [IO.Path]::GetFileName($dll)) | Out-Null
    } finally { $archive.Dispose() }
    if (Test-Path -LiteralPath $zip) {
        [IO.File]::Replace($temp, $zip, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($temp, $zip)
    }
    Write-Host "Updated $zip"
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
