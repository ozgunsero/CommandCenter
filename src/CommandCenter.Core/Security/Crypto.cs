using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Core.Security;

public static class TlsIdentityFactory
{
    /// <summary>ECDSA P-256 öz-imzalı sunucu sertifikası (10 yıl).</summary>
    public static X509Certificate2 Create(string pcId)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN=CommandCenter {pcId}", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(System.Net.IPAddress.Loopback);
        req.CertificateExtensions.Add(san.Build());
        var now = DateTimeOffset.UtcNow.AddDays(-1);
        using var cert = req.CreateSelfSigned(now, now.AddYears(10));
        // Kestrel/SChannel için anahtarın kalıcı (exportable) olması gerekir.
        var pfx = cert.Export(X509ContentType.Pfx);
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);
    }

    public static byte[] SpkiSha256(X509Certificate2 cert) =>
        SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo());

    public static string Fingerprint(X509Certificate2 cert) => Base64Url.Encode(SpkiSha256(cert));
}

/// <summary>İmzalanan bayt dizilerinin kanonik düzeni (03-guvenlik.md §3, 02 §3.2).</summary>
public static class SignaturePayloads
{
    // pair: utf8("ccbridge-pair-v1") ‖ server_nonce(32) ‖ cert_fp(32) ‖ pairing_token(16)
    public static byte[] Pair(byte[] serverNonce, byte[] certFp, byte[] pairingToken) =>
        Concat(Encoding.UTF8.GetBytes(ProtocolInfo.PairLabel), serverNonce, certFp, pairingToken);

    // auth: utf8("ccbridge-auth-v1") ‖ server_nonce(32) ‖ client_nonce(32) ‖ cert_fp(32) ‖ utf8(device_id) ‖ int64be(ts)
    public static byte[] Auth(byte[] serverNonce, byte[] clientNonce, byte[] certFp, string deviceId, long ts)
    {
        var tsBytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(tsBytes, ts);
        return Concat(Encoding.UTF8.GetBytes(ProtocolInfo.AuthLabel), serverNonce, clientNonce, certFp,
            Encoding.UTF8.GetBytes(deviceId), tsBytes);
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var p in parts) { p.CopyTo(result, offset); offset += p.Length; }
        return result;
    }
}

public static class DeviceKeys
{
    /// <summary>SPKI(DER) içindeki P-256 açık anahtarıyla imza doğrular. DER (Android) ve P1363 (64 bayt) kabul edilir.</summary>
    public static bool Verify(byte[] spki, byte[] payload, byte[] signature)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
            if (ecdsa.KeySize != 256) return false;
            var format = signature.Length == 64
                ? DSASignatureFormat.IeeeP1363FixedFieldConcatenation
                : DSASignatureFormat.Rfc3279DerSequence;
            return ecdsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, format);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public static bool IsValidP256Spki(byte[] spki)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spki, out var read);
            return read == spki.Length && ecdsa.KeySize == 256;
        }
        catch (CryptographicException) { return false; }
    }
}

public static class VerifyCode
{
    /// <summary>6 haneli doğrulama kodu: HMAC-SHA256(token, pubkey ‖ fp) → ilk 4 bayt (big-endian) mod 10^6.</summary>
    public static string Compute(byte[] pairingToken, byte[] devicePubkey, byte[] certFp)
    {
        var data = new byte[devicePubkey.Length + certFp.Length];
        devicePubkey.CopyTo(data, 0);
        certFp.CopyTo(data, devicePubkey.Length);
        var mac = HMACSHA256.HashData(pairingToken, data);
        var n = BinaryPrimitives.ReadUInt32BigEndian(mac) % 1_000_000;
        return n.ToString("D6");
    }
}
