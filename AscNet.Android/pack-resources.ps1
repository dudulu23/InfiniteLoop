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

$files = Get-ChildItem $source -Recurse -File | Where-Object {
    $relative = $_.FullName.Substring($source.Length + 1)
    $parts = $relative.Split('\')
    $skip = $false
    foreach ($part in $parts) { if ($skipDirs -contains $part) { $skip = $true } }
    (-not $skip) -and ($skipExt -notcontains $_.Extension.ToLower())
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
