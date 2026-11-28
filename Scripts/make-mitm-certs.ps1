#Requires -Version 5.1
<#
.SYNOPSIS
    生成 MITM 用的本地 CA 与 CDN 服务器证书（一次性，产物放在 AscNet.Android/certs）。

.DESCRIPTION
    客户端自带 network_security_config 且信任 user 证书，所以手机端只需安装 ascnet-ca.crt（用户证书），
    不需要 root / 系统证书。App 用 ascnet-cdn.pfx（含私钥）接管 prod-zspns-txcdn.kurogame.com 的 TLS。
#>
[CmdletBinding()]
param(
    [string]$Password = "ascnet-mitm",
    [string[]]$DnsNames = @("prod-zspns-txcdn.kurogame.com", "*.kurogame.com", "kurogame.com", "*.kurogame.net")
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Security

$repo = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $repo "AscNet.Android\certs"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# .NET Framework 里 X509Certificate2.PrivateKey 只接受 CAPI 密钥，所以必须用 RSACryptoServiceProvider。
function New-Rsa { New-Object System.Security.Cryptography.RSACryptoServiceProvider(2048) }

Write-Host "[1/3] 生成 CA…"
$caKey = New-Rsa
$caReq = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest(
    "CN=AscNet Local CA, O=AscNet", $caKey,
    [System.Security.Cryptography.HashAlgorithmName]::SHA256,
    [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
$caReq.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension($true, $false, 0, $true)))
$caUsage = [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyCertSign -bor
           [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::CrlSign
$caReq.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509KeyUsageExtension($caUsage, $true)))
$caReq.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509SubjectKeyIdentifierExtension($caReq.PublicKey, $false)))
$ca = $caReq.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddYears(10))

Write-Host "[2/3] 生成 CDN 服务器证书（$($DnsNames -join ', ')）…"
$leafKey = New-Rsa
$leafReq = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest(
    "CN=prod-zspns-txcdn.kurogame.com", $leafKey,
    [System.Security.Cryptography.HashAlgorithmName]::SHA256,
    [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
$leafReq.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension($false, $false, 0, $true)))
$leafUsage = [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature -bor
             [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyEncipherment
$leafReq.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509KeyUsageExtension($leafUsage, $true)))
$san = New-Object System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder
foreach ($name in $DnsNames) { $san.AddDnsName($name) }
$leafReq.CertificateExtensions.Add($san.Build())
$eku = New-Object System.Security.Cryptography.OidCollection
[void]$eku.Add((New-Object System.Security.Cryptography.Oid("1.3.6.1.5.5.7.3.1")))   # serverAuth
$leafReq.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension($eku, $false)))

$serial = New-Object byte[] 8
(New-Object System.Security.Cryptography.RNGCryptoServiceProvider).GetBytes($serial)
$leaf = $leafReq.Create($ca, [DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddYears(5), $serial)

Write-Host "[3/3] 导出…"
$caPemPath = Join-Path $outDir "ascnet-ca.crt"
$caDer = $ca.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert)
$b64 = [Convert]::ToBase64String($caDer, [Base64FormattingOptions]::InsertLineBreaks)
$pem = "-----BEGIN CERTIFICATE-----`r`n$b64`r`n-----END CERTIFICATE-----`r`n"
[System.IO.File]::WriteAllText($caPemPath, $pem, (New-Object System.Text.UTF8Encoding($false)))

$leafPfxPath = Join-Path $outDir "ascnet-cdn.pfx"
# .NET Framework 的 CertificateRequest.Create 只返回公钥证书：把私钥挂上去再导出 PKCS#12。
$leafDer = [byte[]]$leaf.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert)
$leafPublic = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($leafDer)
$leafPublic.PrivateKey = $leafKey
[System.IO.File]::WriteAllBytes($leafPfxPath, $leafPublic.Export(
    [System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $Password))

[System.IO.File]::WriteAllText((Join-Path $outDir "ascnet-cdn.password.txt"), $Password,
    (New-Object System.Text.UTF8Encoding($false)))

Write-Host ""
Write-Host "CA 证书（装到手机）: $caPemPath"
Write-Host "服务器证书（打进 APK）: $leafPfxPath"
Write-Host "PFX 口令: $Password"
Write-Host ("CA SHA256: " + [BitConverter]::ToString(
    (New-Object System.Security.Cryptography.SHA256Managed).ComputeHash($caDer)).Replace("-", ""))
Write-Host ("Leaf 有效期至: " + $leaf.NotAfter.ToString("yyyy-MM-dd"))
