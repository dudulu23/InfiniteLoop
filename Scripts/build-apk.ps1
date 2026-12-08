#Requires -Version 5.1
<#
.SYNOPSIS
    一条命令把 AscNet 服务端打成 Android APK（SQLite 后端，不需要 MongoDB）。

.DESCRIPTION
    产物固定输出到 dist/AscNet.apk（arm64 单 ABI），签名固定
    （见 AscNet.Android/signing.props），因此可以直接覆盖安装、存档保留。

    每次都是全量打包：AscNet.Android\obj/bin 先清空，资源 zip 也重打。
    增量构建实测不可用——留下的 libxamarin-app.so 与 dex 不匹配，APK 装上去启动就崩
    （UnsatisfiedLinkError: No implementation found for n_onCreate，且只清
    app_shared_libraries 也修不好）。全量打包大约 3–4 分钟。

.PARAMETER Install
    打包后用 adb 覆盖安装到已连接的设备。

.PARAMETER Serial
    adb 设备序列号，多设备时用（例如 127.0.0.1:16384 或 192.168.200.102:37471）。

.PARAMETER Configuration
    Release（默认）或 Debug。

.EXAMPLE
    .\Scripts\build-apk.ps1
    .\Scripts\build-apk.ps1 -Install -Serial 192.168.200.102:37471
#>
[CmdletBinding()]
param(
    [switch]$Install,
    [string]$Serial,
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo "AscNet.Android\AscNet.Android.csproj"
$outDir = Join-Path $repo "dist"
$apk = Join-Path $outDir "AscNet.apk"
$watch = [System.Diagnostics.Stopwatch]::StartNew()

function Step($text) {
    Write-Host ("[{0,6:N1}s] {1}" -f $watch.Elapsed.TotalSeconds, $text)
}

function Fail($message) {
    Write-Host ""
    Write-Host "[x] $message" -ForegroundColor Red
    exit 1
}

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
if (-not $dotnet) { Fail "找不到 dotnet，请先安装 .NET SDK。" }

# --- 一次性前置检查（缺什么就打印一条能直接复制的命令） -----------------------------
$workloads = (& $dotnet workload list 2>&1) -join "`n"
if ($workloads -notmatch "android") {
    Write-Host "[!] 尚未安装 Android workload。可用镜像安装（本机 nuget.org 仅约 29 KB/s，镜像约 11 MB/s）：" -ForegroundColor Yellow
    Write-Host "    dotnet workload install android ``"
    Write-Host "      --source https://mirrors.huaweicloud.com/artifactory/api/nuget/v3/nuget-remote/index.json ``"
    Write-Host "      --source https://api.nuget.org/v3/index.json --ignore-failed-sources"
    Write-Host "    # Android SDK（一次）："
    Write-Host "    dotnet build `"$project`" -t:InstallAndroidDependencies -f net10.0-android ``"
    Write-Host "      -p:AcceptAndroidSDKLicenses=True -p:AndroidSdkDirectory=`"$env:LOCALAPPDATA\Android\Sdk`""
    Fail "环境不完整。"
}

if (-not (Test-Path $project)) { Fail "找不到 $project" }

# 有 signing.props 就用固定签名（覆盖安装、存档保留），否则退回 debug 签名并提醒。
# csproj 会在文件存在时自动 Import，这里只做提示。
$signing = Join-Path $repo "AscNet.Android\signing.props"
if (Test-Path $signing) {
    Write-Host "[i] 使用固定签名：$signing"
} else {
    Write-Host "[!] 没有 AscNet.Android\signing.props，将使用 debug 签名（可能无法覆盖安装）。" -ForegroundColor Yellow
}

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# Android 增量构建在“新增类型”后会留下与 dex 不匹配的 libxamarin-app.so，
# 装到设备上表现为 UnsatisfiedLinkError: No implementation found for n_onCreate。
# 实测只清 app_shared_libraries 也修不好，所以每次都整体清 obj/bin。
$objDir = Join-Path $repo "AscNet.Android\obj"
$binDir = Join-Path $repo "AscNet.Android\bin"
foreach ($dir in @($objDir, $binDir)) {
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir -ErrorAction SilentlyContinue }
}
if (Test-Path $objDir) { Fail "无法清理 $objDir（被占用？），继续打包会生成无法启动的 APK。" }
Step "已清理中间产物"

# 资源先打成一个 zip：App 冷启动时一次性解压，比逐个复制 1400+ 个 asset 快数倍。
$packer = Join-Path $repo "AscNet.Android\pack-resources.ps1"
$bundle = Join-Path $repo "AscNet.Android\obj\ascnet-resources.zip"
if (Test-Path $packer) {
    Step "打包资源 → ascnet-resources.zip"
    & powershell -NoProfile -ExecutionPolicy Bypass -File $packer -Source (Join-Path $repo "Resources") -Target $bundle
    if ($LASTEXITCODE -ne 0) { Fail "资源打包失败。" }

    # 服务器 mod 单独打一个包：装机后解到 <files>/server/ServerMods，App 里的「服务器 Mod」开关直接改 mod.json。
    $modsSource = Join-Path $repo "ServerMods"
    $modsBundle = Join-Path $repo "AscNet.Android\obj\ascnet-servermods.zip"
    if (Test-Path $modsSource) {
        Step "打包服务器 mod → ascnet-servermods.zip"
        & powershell -NoProfile -ExecutionPolicy Bypass -File $packer -Source $modsSource -Target $modsBundle
        if ($LASTEXITCODE -ne 0) { Fail "服务器 mod 打包失败。" }
    } else {
        Step "没有 ServerMods/ 目录，跳过服务器 mod 打包"
    }
}

Step "编译 + 打包（$Configuration, net10.0-android, arm64）…"
& $dotnet publish $project `
    -f net10.0-android `
    -c $Configuration `
    -p:AndroidPackageFormat=apk `
    -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { Fail "编译失败。" }

$built = Get-ChildItem (Join-Path $repo "AscNet.Android\bin\$Configuration\net10.0-android") -Filter "*-Signed.apk" -Recurse -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $built) {
    $built = Get-ChildItem (Join-Path $repo "AscNet.Android\bin\$Configuration\net10.0-android") -Filter "*.apk" -Recurse -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
}
if (-not $built) { Fail "没有找到 APK 产物。" }

Copy-Item $built.FullName $apk -Force
$hash = (Get-FileHash $apk -Algorithm SHA256).Hash
$size = [math]::Round((Get-Item $apk).Length / 1MB, 1)

Step "完成：$apk（$size MB）"
Write-Host "      SHA256: $hash"

if ($Install) {
    $adb = (Get-Command adb -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
    if (-not $adb) {
        $sdkAdb = Join-Path $env:LOCALAPPDATA "Android\Sdk\platform-tools\adb.exe"
        if (Test-Path $sdkAdb) { $adb = $sdkAdb }
    }
    if (-not $adb) { Fail "找不到 adb，无法自动安装。" }
    $adbArgs = @()
    if ($Serial) { $adbArgs += @("-s", $Serial) }
    Step "覆盖安装到设备$(if ($Serial) { "（$Serial）" })…"
    & $adb @adbArgs install -r $apk
    if ($LASTEXITCODE -ne 0) { Fail "adb install 失败。" }
}

$watch.Stop()
Step "总用时 $([math]::Round($watch.Elapsed.TotalSeconds, 1)) 秒"
