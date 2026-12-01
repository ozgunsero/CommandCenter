using CommandCenter.Core.Devices;
using CommandCenter.Core.Protocol;

namespace CommandCenter.Core.Security;

/// <summary>auth.response doğrulaması (03-guvenlik.md §3).</summary>
public sealed class Authenticator(DeviceRegistry devices, TimeProvider clock)
{
    public static readonly TimeSpan MaxSkew = TimeSpan.FromSeconds(120);

    public DeviceRecord Verify(AuthResponse a, byte[] serverNonce, byte[] certFp)
    {
        if (a.Proto < ProtocolInfo.MinVersion || a.Proto > ProtocolInfo.Version)
            throw new UnsupportedVersionException();

        var device = devices.Get(a.DeviceId);
        if (device is null || device.Revoked)
            throw new ProtocolException(ErrorCodes.Unauthenticated, "cihaz tanınmıyor");

        var skew = clock.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(a.Ts);
        if (skew.Duration() > MaxSkew)
            throw new ProtocolException(ErrorCodes.Unauthenticated, "zaman damgası geçersiz (saat farkı)");

        if (!Base64Url.TryDecode(a.ClientNonce, out var clientNonce) || clientNonce.Length != 32 ||
            !Base64Url.TryDecode(a.Sig, out var sig))
            throw new ProtocolException(ErrorCodes.BadRequest, "nonce/imza biçimi geçersiz");

        var payload = SignaturePayloads.Auth(serverNonce, clientNonce, certFp, a.DeviceId, a.Ts);
        if (!DeviceKeys.Verify(Base64Url.Decode(device.PublicKey), payload, sig))
            throw new ProtocolException(ErrorCodes.Unauthenticated, "imza doğrulanamadı");

        return device;
    }
}

public sealed class UnsupportedVersionException() : Exception("desteklenmeyen protokol sürümü");
