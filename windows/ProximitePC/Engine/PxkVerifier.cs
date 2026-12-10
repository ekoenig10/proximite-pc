using System.Security.Cryptography;

namespace ProximitePC.Engine;

public enum PxkStatus
{
    Ok,
    PasDeCle,
    Format,
    AutreCle,
    HorsFenetre,
    Rejeu,
    HmacInvalide,
}

/// <summary>
/// Verification des annonces chiffrees PXK1 (donnees constructeur, company ID 0xFFFF, 19 octets) :
/// <code>
/// [0]      version = 0x01
/// [1..4]   identifiant de cle = SHA-256(cle)[0..4]
/// [5..8]   compteur = temps Unix / 30 s (big-endian)
/// [9..18]  HMAC-SHA256(cle, "PXK1" || compteur)[0..10]
/// </code>
/// Fenetres -1/0/+1 acceptees, anti-rejeu (compteur jamais inferieur au plus grand deja accepte),
/// comparaison du tag en temps constant.
/// </summary>
public sealed class PxkVerifier
{
    public const ushort CompanyId = 0xFFFF;
    public const byte Version = 0x01;
    public const int PayloadLength = 19;
    public const int WindowSeconds = 30;
    public const int Tolerance = 1;
    private static readonly byte[] Tag = "PXK1"u8.ToArray();

    private readonly object _lock = new();
    private readonly byte[]? _key;
    private readonly byte[]? _keyId;
    private long _maxAccepted = -1;
    private long _cachedCounter = -1;
    private byte[]? _cachedTag;

    public PxkVerifier(byte[]? key)
    {
        if (key is { Length: > 0 })
        {
            if (key.Length != 32) throw new ArgumentException("Cle de 32 octets attendue.", nameof(key));
            _key = (byte[])key.Clone();
            _keyId = ComputeKeyId(_key);
        }
    }

    public bool HasKey => _key is not null;
    public int Rejects { get; private set; }
    public string LastRejectReason { get; private set; } = "";
    /// <summary>Dernier compteur vu (accepte ou rejete) — jamais le HMAC.</summary>
    public long LastCounter { get; private set; } = -1;
    /// <summary>keyId public (8 hex) du dernier payload parse, ou vide.</summary>
    public string LastKeyIdHex { get; private set; } = "";

    public static byte[] ComputeKeyId(byte[] key) => SHA256.HashData(key).AsSpan(0, 4).ToArray();

    public static long CurrentCounter(DateTimeOffset now) => now.ToUnixTimeSeconds() / WindowSeconds;

    /// <summary>Calcule le tag HMAC tronque (10 octets) pour un compteur.</summary>
    public static byte[] ComputeTag(byte[] key, long counter)
    {
        Span<byte> msg = stackalloc byte[8];
        Tag.CopyTo(msg);
        WriteCounter(msg[4..], counter);
        return HMACSHA256.HashData(key, msg).AsSpan(0, 10).ToArray();
    }

    /// <summary>Construit une annonce valide (tests et signal de demonstration).</summary>
    public static byte[] BuildPayload(byte[] key, long counter)
    {
        var p = new byte[PayloadLength];
        p[0] = Version;
        ComputeKeyId(key).CopyTo(p, 1);
        WriteCounter(p.AsSpan(5, 4), counter);
        ComputeTag(key, counter).CopyTo(p, 9);
        return p;
    }

    private static void WriteCounter(Span<byte> dest, long counter)
    {
        dest[0] = (byte)(counter >> 24);
        dest[1] = (byte)(counter >> 16);
        dest[2] = (byte)(counter >> 8);
        dest[3] = (byte)counter;
    }

    public PxkStatus Verify(ReadOnlySpan<byte> data) => Verify(data, DateTimeOffset.UtcNow);

    public PxkStatus Verify(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (_key is null || _keyId is null) return PxkStatus.PasDeCle;
        if (data.Length != PayloadLength || data[0] != Version) return PxkStatus.Format;

        LastKeyIdHex = Convert.ToHexString(data.Slice(1, 4).ToArray()).ToLowerInvariant();
        if (!data.Slice(1, 4).SequenceEqual(_keyId)) return PxkStatus.AutreCle;

        long counter = ((long)data[5] << 24) | ((long)data[6] << 16) | ((long)data[7] << 8) | data[8];
        LastCounter = counter;
        long current = CurrentCounter(now);

        lock (_lock)
        {
            if (Math.Abs(counter - current) > Tolerance) return Reject(PxkStatus.HorsFenetre, "hors_fenetre");
            if (counter < _maxAccepted) return Reject(PxkStatus.Rejeu, "rejeu");

            if (_cachedCounter != counter || _cachedTag is null)
            {
                _cachedTag = ComputeTag(_key, counter);
                _cachedCounter = counter;
            }

            // Comparaison en temps constant
            if (!CryptographicOperations.FixedTimeEquals(_cachedTag, data.Slice(9, 10)))
                return Reject(PxkStatus.HmacInvalide, "hmac_invalide");

            if (counter > _maxAccepted) _maxAccepted = counter;
            return PxkStatus.Ok;
        }
    }

    /// <summary>Vérifie la marque version APK (informative) avec la clé courante et le dernier compteur accepté.</summary>
    public bool TryReadApkVersionCode(ReadOnlySpan<byte> versionRaw, long counter, out int versionCode)
    {
        versionCode = 0;
        if (_key is null) return false;
        return PxkApkVersion.TryParse(versionRaw, _key, counter, out versionCode);
    }

    /// <summary>Marque version pour [centerCounter]−1 / 0 / +1.</summary>
    public bool TryReadApkVersionNearCounter(ReadOnlySpan<byte> versionRaw, long centerCounter, out int versionCode)
    {
        versionCode = 0;
        if (_key is null || centerCounter < 0) return false;
        return PxkApkVersion.TryParseNearCounter(versionRaw, _key, centerCounter, out versionCode, out _);
    }

    /// <summary>Marque version pour LastCounter−1 / LastCounter / LastCounter+1.</summary>
    public bool TryReadApkVersionNearLastCounter(ReadOnlySpan<byte> versionRaw, out int versionCode) =>
        TryReadApkVersionNearCounter(versionRaw, LastCounter, out versionCode);

    private PxkStatus Reject(PxkStatus status, string reason)
    {
        Rejects++;
        LastRejectReason = reason;
        return status;
    }
}
