param([string]$GameDir = (Split-Path $PSScriptRoot), [string]$LegacyPlugins)
$ErrorActionPreference = 'Stop'
$dest = Join-Path $PSScriptRoot 'output'
$items = @()
function Add-PayloadFile($source,$relative) {
    $target = Join-Path $dest $relative
    [IO.Directory]::CreateDirectory((Split-Path $target)) | Out-Null
    Copy-Item -LiteralPath $source -Destination $target -Force
    (Get-FileHash -LiteralPath $target).Hash + '  ' + $relative
}
foreach($file in @('winhttp.dll','doorstop_config.ini','BepInEx\patchers\KKS_ExtensibleSaveFormat_Patcher.dll') +
    @(Get-ChildItem "$GameDir\BepInEx\core\*.dll" | ForEach-Object {"BepInEx\core\$($_.Name)"})) {
    $items += Add-PayloadFile "$GameDir\$file" $file
}
$plugins = "$GameDir\BepInEx\plugins"
$files = @(
 'KKSAPI.dll','KKSAPI.NativeHelper.dll','KKSPE.dll','NodesConstraints.dll','Timeline.dll','VideoExport.dll',
 'KKS_Plugins\KKS_MaterialEditor.dll','KKS_ShaderManagementTool.dll',
 'KKS_PostProcessingEffect.dll','KKS_PostProcessResources.asset','KKS_BrowserFolders.dll',
 'BetterPenetration\KKS_Studio_BetterPenetration.dll','BetterPenetration\LICENSE',
 'ModBoneImplantor.dll','KKS_Plugins\KKS_UncensorSelector.dll','MoreAccessories.dll',
 'OverlayMods\KKS_OverlayMods.dll','OverlayMods\LICENSE','ConfigurationManager\ConfigurationManager.dll','ConfigurationManager\LICENSE',
 'KKS_BepisPlugins\KKS_ExtensibleSaveFormat.dll','KKS_BepisPlugins\KKS_Sideloader.dll',
 'KKS_BepisPlugins\ICSharpCode.SharpZipLib.dll','KKS_BepisPlugins\KKS_Screencap.dll','KKS_BepisPlugins\LICENSE',
 'XUnity.ResourceRedirector\XUnity.ResourceRedirector.dll','XUnity.ResourceRedirector\XUnity.ResourceRedirector.BepInEx.dll',
 'VideoExport\VideoExportZeroCopy.dll','VideoExport\ffmpeg\amf-mft-mjpeg-decoder64.dll',
 'VideoExport\ffmpeg\amfrt64.dll','VideoExport\ffmpeg\ffmpeg-64.exe','VideoExport\ffmpeg\ffmpeg.exe',
 'VideoExport\ffmpeg\LICENSE.txt','VideoExport\gifski\gifski.exe','VideoExport\gifski\LICENSE'
)
foreach ($file in $files) { $items += Add-PayloadFile "$plugins\$file" "BepInEx\plugins\$file" }
$items += Add-PayloadFile "$PSScriptRoot\bin\KK_SceneCardFittingToolkit.dll" 'BepInEx\plugins\kk_scenecardfittingtoolkit.dll'
foreach ($file in 'config.json','export_watch.py') {
    $items += Add-PayloadFile "$PSScriptRoot\watch\$file" "BepInEx\plugins\kk_scenecardfittingtoolkit_watch\$file"
}
if ($LegacyPlugins) {
    foreach ($file in 'KKS_JetPack.dll','KKS_AccStateSync.dll') {
        $items += Add-PayloadFile "$LegacyPlugins\Madevil\$file" "Optional\BepInEx\plugins\Madevil\$file"
    }
}
$items | Set-Content -Encoding ASCII "$dest\payload.sha256"
Write-Host "Published $($items.Count) files."

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $dest 'SceneCardFittingToolkit.zip'
$temp = "$zip.tmp"
$archive = [IO.Compression.ZipFile]::Open($temp, 'Create')
try {
    $paths = @('run.bat','install.ps1','payload.sha256','README.md') + @($items | ForEach-Object { $_.Substring(66) })
    $paths += '安装说明.txt'
    foreach ($file in $paths) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, "$dest\$file", $file.Replace('\','/')) | Out-Null
    }
} finally { $archive.Dispose() }
Move-Item -LiteralPath $temp -Destination $zip -Force
Write-Host "Created $zip"
