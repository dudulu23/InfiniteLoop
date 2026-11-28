using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

// Generates the MITM CA and the CDN leaf certificate used by AscNet.Android's ClientBridge.
// Usage: dotnet run --project Scripts/CertGen -- <output-dir>
string outDir = args.Length > 0 ? args[0] : ".";
const string password = "ascnet-mitm";
Directory.CreateDirectory(outDir);

using RSA caKey = RSA.Create(2048);
CertificateRequest caRequest = new("CN=AscNet Local CA, O=AscNet", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
caRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caRequest.PublicKey, false));
using X509Certificate2 ca = caRequest.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(10));

using RSA leafKey = RSA.Create(2048);
CertificateRequest leafRequest = new("CN=prod-zspns-txcdn.kurogame.com", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
leafRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
    X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));

SubjectAlternativeNameBuilder san = new();
foreach (string name in new[]
{
    "prod-zspns-txcdn.kurogame.com", "pro-cdn-sdk.kurogame.com", "sdkapi.kurogame.com",
    "kurogame.com", "*.kurogame.com",
    "kurogame.net", "*.kurogame.net",
    "kurogame.xyz", "*.kurogame.xyz",
    "kurogames.com", "*.kurogames.com",
    "kurogames.net", "*.kurogames.net",
    "pgr-game.com", "*.pgr-game.com",
    "zspms-game.com", "*.zspms-game.com"
})
{
    san.AddDnsName(name);
}

leafRequest.CertificateExtensions.Add(san.Build());
leafRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
    [new Oid("1.3.6.1.5.5.7.3.1")], false));

using X509Certificate2 leaf = leafRequest.Create(ca, DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5),
    RandomNumberGenerator.GetBytes(8));
using X509Certificate2 leafWithKey = leaf.CopyWithPrivateKey(leafKey);

File.WriteAllBytes(Path.Combine(outDir, "ascnet-cdn.pfx"), leafWithKey.Export(X509ContentType.Pkcs12, password));
File.WriteAllText(Path.Combine(outDir, "ascnet-ca.crt"), ca.ExportCertificatePem() + Environment.NewLine);
File.WriteAllText(Path.Combine(outDir, "ascnet-cdn.password.txt"), password);

Console.WriteLine($"CA={ca.Subject}");
Console.WriteLine($"Leaf={leafWithKey.Subject} hasKey={leafWithKey.HasPrivateKey} until {leafWithKey.NotAfter:yyyy-MM-dd}");
Console.WriteLine($"CA sha256={Convert.ToHexString(SHA256.HashData(ca.RawData))}");
