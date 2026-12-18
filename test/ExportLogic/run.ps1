$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$dotnet = Join-Path $root '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$ffmpeg = Join-Path $root '..\BepInEx\plugins\VideoExport\ffmpeg\ffmpeg-64.exe'
if (-not (Test-Path $ffmpeg)) { $ffmpeg = 'ffmpeg' }

function Invoke-TestEncoder {
    & $ffmpeg -nostdin -hide_banner -loglevel error -y @args
    if ($LASTEXITCODE -ne 0) { throw 'FFmpeg 测试片段生成失败' }
}

& $dotnet build $PSScriptRoot -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw '测试项目编译失败' }
$work = Join-Path $PSScriptRoot 'obj\media'
New-Item -ItemType Directory -Force -Path $work | Out-Null
Push-Location $work
try {
    Invoke-TestEncoder -f lavfi -i testsrc2=size=128x96:rate=60 '-frames:v' 12 '-c:v' libx264 -preset ultrafast avc.mp4
    Invoke-TestEncoder -i avc.mp4 '-c:v' libx265 -preset ultrafast -x265-params 'log-level=error:pools=2' '-tag:v' hvc1 hevc.mp4
    Set-Content list.txt -Encoding ascii -Value @('file hevc.mp4','file hevc.mp4')
    Invoke-TestEncoder -f concat -safe 0 -i list.txt -c copy -movflags +faststart merged.mp4
    & (Join-Path $PSScriptRoot 'bin\Release\net46\ExportLogic.exe') $work
    if ($LASTEXITCODE -ne 0) { throw '导出逻辑测试失败' }
}
finally { Pop-Location }
