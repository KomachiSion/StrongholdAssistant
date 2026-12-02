$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
[xml]$props = Get-Content -LiteralPath 'Directory.Build.props' -Raw
$version = $props.SelectSingleNode('/Project/PropertyGroup/Version[not(@Condition)]').InnerText
if ($version -notmatch '^\d+\.\d+\.\d+-keyban\.\d+$') { throw 'Invalid fork version' }
function Run([scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "Command failed: $Command ($LASTEXITCODE)" }
}
$root = (Get-Location).Path
$release = [IO.Path]::GetFullPath('out/fork-release')
New-Item -ItemType Directory -Force $release | Out-Null
$publish = Join-Path ([IO.Path]::GetFullPath('out')) ('fork-stage-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $publish -Force | Out-Null
Write-Output "Staging: $publish"
# 项目依赖变化或测试 restore 覆盖了 RID 资产时才重新恢复。
$restoreFiles = & git ls-files -- '*.csproj' '*.props' '*.targets' '*NuGet.Config' '*nuget.config' 'global.json'
if ($LASTEXITCODE -ne 0) { throw '读取 restore 输入失败。' }
$restoreHash = (@($restoreFiles | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash }) -join ':')
New-Item -ItemType Directory -Force out | Out-Null
$restoreCache = 'out/publish-restore.txt'
$assetsPath = 'src/StrongholdAssistant.Host/obj/project.assets.json'
$hasRid = $false
if (Test-Path $assetsPath) {
    $assets = Get-Content $assetsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $hasRid = @($assets.targets.PSObject.Properties.Name | Where-Object { $_ -like '*/win-x64' }).Count -gt 0
}
if (!$hasRid -or !(Test-Path $restoreCache) -or (Get-Content $restoreCache -Raw).Trim() -ne $restoreHash) {
    Run { dotnet restore src/StrongholdAssistant.Host -r win-x64 -p:ReleaseBuild=true -p:ForkPreview=true }
    Set-Content $restoreCache $restoreHash -Encoding ASCII
}
Run { dotnet publish src/StrongholdAssistant.Host -c Release -r win-x64 --self-contained true --no-restore -p:ReleaseBuild=true -p:ForkPreview=true -p:DebugType=None -p:DebugSymbols=false -o (Join-Path $publish app) }
# sa 命令行（任务 392）和宿主同一运行时，发布到同一个 app 目录，只多出 sa.exe、sa.dll
Run { dotnet publish src/StrongholdAssistant.Cli -c Release -r win-x64 --self-contained true -p:ReleaseBuild=true -p:ForkPreview=true -p:DebugType=None -p:DebugSymbols=false -o (Join-Path $publish app) }
foreach ($dir in @('data','ui')) {
    Move-Item -LiteralPath (Join-Path $publish "app/$dir") -Destination $publish
}
# 用 SDK 自带的 Roslyn 和 Windows 自带的 .NET Framework 引用编译稳定的小启动器。
$sdk = (dotnet --list-sdks | Select-Object -Last 1) -replace '^([^ ]+) \[(.+)\]$', '$2/$1'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
Run { dotnet "$sdk/Roslyn/bincore/csc.dll" /nologo /noconfig /nostdlib /target:winexe /platform:x64 /optimize+ /deterministic+ "/reference:$framework/mscorlib.dll" "/reference:$framework/System.dll" "/reference:$framework/System.Windows.Forms.dll" /win32icon:branding/icon.ico "/out:$publish/StrongholdAssistant.exe" src/Launcher/Launcher.cs }

foreach ($name in @('LICENSE','LICENSE.upstream','NOTICE','ASSETS.md')) {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $publish
}
# 与上游独立运行包一致，随包携带本机已安装的 x64 VC++ 运行库。
foreach ($name in @('msvcp140.dll','msvcp140_1.dll','msvcp140_2.dll','msvcp140_atomic_wait.dll','msvcp140_codecvt_ids.dll','vcruntime140.dll','vcruntime140_1.dll','concrt140.dll')) {
    Copy-Item -LiteralPath (Join-Path ([Environment]::SystemDirectory) $name) -Destination (Join-Path $publish 'app/runtimes/win-x64/native')
}
Get-ChildItem -LiteralPath $publish -File -Recurse | Where-Object { $_.Extension -in @('.pdb', '.xml') -or $_.Name -eq 'createdump.exe' } | Remove-Item -Force
# 产品只做图像匹配，不使用 OpenCV 视频解码插件。
Get-ChildItem -LiteralPath $publish -File -Recurse -Filter 'opencv_videoio_ffmpeg*.dll' | Remove-Item -Force
# Maa 的包通过内容复制带入所有平台文件；只裁剪本次生成的发布目录。
$unused = @(Get-ChildItem -LiteralPath (Join-Path $publish 'app/runtimes') -Directory | Where-Object Name -ne 'win-x64')
$unused += Get-Item -LiteralPath (Join-Path $publish 'app/MaaAgentBinary') -ErrorAction SilentlyContinue
foreach ($item in $unused) {
    $target = [IO.Path]::GetFullPath($item.FullName)
    if (!$target.StartsWith($publish + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw '裁剪路径必须位于本次发布目录内。'
    }
    Remove-Item -LiteralPath $target -Recurse -Force
}
Copy-Item docs/key-ban-risk.md (Join-Path $publish 'FORK-NOTES.md')
$zip = Join-Path $release "StrongholdAssistant-v$version-win-x64.zip"
& scripts/package-zip.ps1 -Publish $publish -Zip $zip
$verify = $publish + '-verify'
Expand-Archive -LiteralPath $zip -DestinationPath $verify
foreach ($path in @('StrongholdAssistant.exe','app/StrongholdAssistant.exe','app/sa.exe','ui/index.html','data/operators.json')) {
    if ((Get-FileHash -LiteralPath (Join-Path $verify $path)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $publish $path)).Hash) { throw "Archive checksum mismatch: $path" }
}
$sample = [IO.Path]::GetFullPath('src/StrongholdAssistant.Tests/TestData/ban-sample-1920x1080.png')
$result = $publish + '-ocr.json'
$p = Start-Process -FilePath (Join-Path $verify 'StrongholdAssistant.exe') -ArgumentList @('--check-recognition', ('"' + $sample + '"'), ('"' + $result + '"')) -WorkingDirectory $verify -PassThru
if (!$p.WaitForExit(120000)) { & taskkill /pid $p.Id /t /f; throw 'Packaged OCR timed out' }
if ($p.ExitCode -ne 0 -or !(Test-Path -LiteralPath $result)) {
    if (Test-Path -LiteralPath $result) { Get-Content -LiteralPath $result }
    throw "Packaged OCR failed: $($p.ExitCode)"
}
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $release 'SHA256SUMS.txt'), "$hash  $([IO.Path]::GetFileName($zip))`n", [Text.Encoding]::ASCII)
