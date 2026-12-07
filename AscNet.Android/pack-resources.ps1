# Packs ..\Resources into one zip so the app extracts it in a single pass instead of 1400+ JNI asset calls.
# ASCII-only on purpose: Windows PowerShell 5.1 reads .ps1 as ANSI unless it has a BOM.
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Target
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$source = (Resolve-Path $Source).Path
$target = [System.IO.Path]::GetFullPath($Target)
$dir = [System.IO.Path]::GetDirectoryName($target)
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }

# Build into a temp file and move into place, so a concurrent/repeated build never leaves a half-written zip.
$temp = $target + ".tmp"
if (Test-Path $temp) { Remove-Item $temp -Force }

$skipDirs = @('.runtime', 'bin', 'obj', 'ascnet-report')
$skipExt = @('.log', '.pcap', '.pcapng', '.zip')

# APK-only trim: this zip travels inside the app, and the on-device server serves the Chinese client, so only the
# newest notice set's Chinese package (SDK id com.kurogame.haru.kuro) is packed (about 9 MB instead of 108 MB).
# The other regional sets and the older version sets are left out; ConfigController.TryGetNoticeVersionDirectory
# answers a missing version from the newest set, and TryReadNoticeFixture falls back to the version-wide set, so a
# trimmed request yields an empty (or InfiniteLoop-only) notice list rather than an error.
# This is packaging-only: the PC build copies the complete Resources tree (AscNet.csproj Content PreserveNewest).
$noticePackage = 'com.kurogame.haru.kuro'
$noticeRoot = Join-Path $source 'Configs\Notices'
$noticeVersion = $null
if (Test-Path $noticeRoot) {
    $newest = Get-ChildItem $noticeRoot -Directory |
        Where-Object { $_.Name -match '^\d+(\.\d+){1,3}$' -and (Test-Path (Join-Path $_.FullName $noticePackage)) } |
        Sort-Object { [version]$_.Name } -Descending |
        Select-Object -First 1
    if ($null -ne $newest) { $noticeVersion = $newest.Name }
}

function Test-KeepFile([string[]] $parts) {
    if ($parts.Length -lt 3 -or $parts[0] -ne 'Configs' -or $parts[1] -ne 'Notices') { return $true }
    if ($null -eq $noticeVersion) { return $true }
    return ($parts.Length -ge 4 -and $parts[2] -eq $noticeVersion -and $parts[3] -eq $noticePackage)
}

$files = Get-ChildItem $source -Recurse -File | Where-Object {
    $relative = $_.FullName.Substring($source.Length + 1)
    $parts = $relative.Split('\')
    $skip = $false
    foreach ($part in $parts) { if ($skipDirs -contains $part) { $skip = $true } }
    (-not $skip) -and ($skipExt -notcontains $_.Extension.ToLower()) -and (Test-KeepFile $parts)
}

$zip = [System.IO.Compression.ZipFile]::Open($temp, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        $entryName = $file.FullName.Substring($source.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $file.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $zip.Dispose()
}

if (Test-Path $target) { Remove-Item $target -Force }
Move-Item -Force $temp $target

$size = [math]::Round((Get-Item $target).Length / 1MB, 1)
Write-Host "[pack] $($files.Count) files -> $target ($size MB)"
