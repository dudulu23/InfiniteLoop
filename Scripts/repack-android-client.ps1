#Requires -Version 5.1
<#
.SYNOPSIS
    一条命令把原版 PGR 安卓客户端改成信任用户 CA 的 AscNet 客户端。

.DESCRIPTION
    只替换 AndroidManifest.xml 指向的 network_security_config.xml，不碰 dex、manifest、
    资源或 il2cpp；然后用 uber-apk-signer 以 v1+v2+v3 重签。

    这一步是确定性的：解包 -> 替换 XML -> 回包 -> 重签 -> 校验 -> 可选 adb 安装。
    重签会改变零售签名，必须先卸载旧版；已下载的游戏资源会丢失。

.PARAMETER Apk
    原版 PGR APK 路径。

.PARAMETER Out
    输出 APK 路径，默认 dist/PGR-ascnet-repacked.apk。

.PARAMETER ApktoolJar
    apktool jar，默认 .runtime/apktool_2.9.3.jar。

.PARAMETER SignerJar
    uber-apk-signer jar，默认 .runtime/uber-apk-signer.jar。

.PARAMETER Java
    java 可执行文件，默认从 PATH 取。

.PARAMETER Adb
    adb 可执行文件，默认从 PATH 取，找不到时用 MuMu 自带 adb。

.PARAMETER Serial
    adb 设备序列号。MuMu 默认是 127.0.0.1:7555。

.PARAMETER Install
    签名后用 adb 卸载旧版并安装。会丢已下载资源，需重新下载约 15 GB。

.PARAMETER ExpectedPackage
    期望的包名，默认 com.kurogame.haru.hero。

.PARAMETER HeapGb
    传给 apktool 的 Java 最大堆，默认 4 GB。

.PARAMETER KeepWorkdir
    保留 .runtime/apktool-work/<guid> 便于排障。

.EXAMPLE
    pwsh Scripts/repack-android-client.ps1 -Apk D:\downloads\PGR-4.9.1.apk -Install -Serial 127.0.0.1:7555
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Apk,
    [string]$Out,
    [string]$ApktoolJar,
    [string]$SignerJar,
    [string]$Java,
    [string]$Adb,
    [string]$Serial,
    [switch]$Install,
    [string]$ExpectedPackage = "com.kurogame.haru.hero",
    [int]$HeapGb = 4,
    [switch]$KeepWorkdir
)

$ErrorActionPreference = "Continue"
$watch = [System.Diagnostics.Stopwatch]::StartNew()
$repo = Split-Path -Parent $PSScriptRoot

function Step($text) {
    Write-Host ("[{0,6:N1}s] {1}" -f $watch.Elapsed.TotalSeconds, $text)
}

function Warn($text) {
    Write-Host "[!] $text" -ForegroundColor Yellow
}

function Fail($text) {
    Write-Host ""
    Write-Host "[x] $text" -ForegroundColor Red
    exit 1
}

if (-not $Java) {
    $cmd = Get-Command java -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $cmd) { Fail "找不到 java，请安装 JDK 17 或用 -Java 指定。" }
    $Java = $cmd.Source
}

if (-not $ApktoolJar) { $ApktoolJar = Join-Path $repo ".runtime\apktool_2.9.3.jar" }
if (-not $SignerJar) { $SignerJar = Join-Path $repo ".runtime\uber-apk-signer.jar" }
if (-not $Out) { $Out = Join-Path $repo "dist\PGR-ascnet-repacked.apk" }
if (-not $Adb) {
    $cmd = Get-Command adb -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) {
        $Adb = $cmd.Source
    } else {
        $mumu = "C:\Program Files\Netease\MuMu\nx_main\adb.exe"
        if (Test-Path -LiteralPath $mumu) { $Adb = $mumu }
    }
}

$template = Join-Path $repo "Scripts\android\repack\network_security_config.xml"
$workRoot = Join-Path $repo ".runtime\apktool-work"

foreach ($pair in @(
    @("原版 APK", $Apk),
    @("apktool jar", $ApktoolJar),
    @("uber-apk-signer jar", $SignerJar),
    @("XML 模板", $template)
)) {
    if (-not (Test-Path -LiteralPath $pair[1])) { Fail "找不到$($pair[0])：$($pair[1])" }
}

$apkFull = (Resolve-Path -LiteralPath $Apk).Path
$outFull = [System.IO.Path]::GetFullPath($Out)
$outDir = Split-Path -Parent $outFull
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

try {
    & $Java -version 2>&1 | Out-Null
} catch {
    Fail "java 无法执行：$Java"
}
if ($LASTEXITCODE -ne 0) { Fail "java 无法执行：$Java" }

$work = Join-Path $workRoot ([guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $work | Out-Null
$decode = Join-Path $work "decoded"

Step "解包（保留 dex）：$apkFull"
& $Java "-Xmx${HeapGb}g" -jar $ApktoolJar d -f -s -o $decode $apkFull 2>&1
if ($LASTEXITCODE -ne 0) { Fail "apktool 解包失败。" }

$manifest = Join-Path $decode "AndroidManifest.xml"
if (-not (Test-Path -LiteralPath $manifest)) { Fail "解包结果里没有 AndroidManifest.xml。" }
$manifestText = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8
$match = [regex]::Match($manifestText, 'android:networkSecurityConfig="@xml/([A-Za-z0-9_.-]+)"')
if (-not $match.Success) {
    Fail "manifest 没有声明 android:networkSecurityConfig，无法靠替换单个 XML 完成改包。"
}
$resourceName = $match.Groups[1].Value
$target = Join-Path $decode "res\xml\$resourceName.xml"
if (-not (Test-Path -LiteralPath $target)) { Fail "找不到 res/xml/$resourceName.xml。" }

Step "替换网络安全性配置：$resourceName.xml"
Copy-Item -LiteralPath $target -Destination "$target.orig" -Force
Copy-Item -LiteralPath $template -Destination $target -Force

$unsigned = Join-Path $work "unsigned.apk"
Step "回打包：$unsigned"
& $Java "-Xmx${HeapGb}g" -jar $ApktoolJar b -f -o $unsigned $decode 2>&1
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $unsigned)) { Fail "apktool 回打包失败。" }

$signDir = Join-Path $work "signed"
New-Item -ItemType Directory -Force -Path $signDir | Out-Null
Step "重签（v1+v2+v3）：$signDir"
& $Java -jar $SignerJar --apks $unsigned --out $signDir --allowResign 2>&1
if ($LASTEXITCODE -ne 0) { Fail "uber-apk-signer 签名失败。" }

$signed = Get-ChildItem -LiteralPath $signDir -Filter "*.apk" -File |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $signed) { Fail "签名输出目录里没有 APK。" }

Copy-Item -LiteralPath $signed.FullName -Destination $outFull -Force
$hash = (Get-FileHash -LiteralPath $outFull -Algorithm SHA256).Hash.ToLowerInvariant()

$aapt = Get-ChildItem -LiteralPath (Join-Path $env:LOCALAPPDATA "Android\Sdk\build-tools") `
    -Filter "aapt.exe" -File -Recurse -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if ($aapt) {
    $badging = (& $aapt dump badging $outFull 2>$null | Out-String)
    $pkgMatch = [regex]::Match($badging, "package:\s+name='([^']+)'")
    if ($pkgMatch.Success -and $pkgMatch.Groups[1].Value -ne $ExpectedPackage) {
        Fail "输出 APK 包名是 $($pkgMatch.Groups[1].Value)，期望 $ExpectedPackage。"
    }
}

if ($Install) {
    if (-not $Adb) { Fail "-Install 需要 adb；安装 Android SDK 或用 -Adb 指定。" }
    if (-not $Serial) {
        $lines = & $Adb devices 2>&1
        $found = $lines | Where-Object { $_ -match "(\S+)\s+device$" } | Select-Object -First 1
        if (-not $found) { Fail "没有已连接的 adb 设备；用 -Serial 指定。" }
        $Serial = ($found -split "\s+")[0]
    }
    Warn "接下来会卸载 $ExpectedPackage，已下载的游戏资源会丢失。"
    & $Adb -s $Serial uninstall $ExpectedPackage 2>&1 | Out-Null
    Step "安装到 $Serial"
    & $Adb -s $Serial install -r $outFull 2>&1
    if ($LASTEXITCODE -ne 0) { Fail "adb install 失败。" }
}

if (-not $KeepWorkdir) {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

Step "完成：$outFull"
Write-Host "SHA256: $hash"
Write-Host "工作目录：$(if ($KeepWorkdir) { $work } else { '已清理（加 -KeepWorkdir 保留）' })"
