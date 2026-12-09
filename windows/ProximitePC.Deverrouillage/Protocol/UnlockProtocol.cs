using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace ProximiteDeverrouillage.Protocol;

/// <summary>État de proximité annoncé dans le jeton (miroir du moteur PXK1 côté exe).</summary>
public enum ProximityState : uint
{
    Proche = 1,
    Hesitant = 2,
    Loin = 3,
}

/// <summary>Jeton binaire 72 o — voir docs/protocole-deverrouillage.md.</summary>
public sealed class UnlockToken
{
    public const uint Magic = 0x55445850; // 'PXDU' LE
    public const ushort Version = 1;
    public const ushort FlagRequireProche = 1;
    public const int Size = 72;
    public const int FreshnessMs = 2000;

    public ushort Flags { get; init; } = FlagRequireProche;
    public long TimestampUnixMs { get; init; }
    public byte[] Nonce { get; init; } = new byte[16];
    public ProximityState State { get; init; }
    public uint KeyIdPrefix { get; init; }
    public byte[] Mac { get; init; } = new byte[32];

    public byte[] ToBytes()
    {
        var buf = new byte[Size];
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0), Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(4), Version);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6), Flags);
        BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(8), TimestampUnixMs);
        Nonce.CopyTo(buf, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(32), (uint)State);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(36), KeyIdPrefix);
        Mac.CopyTo(buf, 40);
        return buf;
    }

    public static bool TryParse(ReadOnlySpan<byte> data, out UnlockToken? token)
    {
        token = null;
        if (data.Length != Size) return false;
        if (BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic) return false;
        if (BinaryPrimitives.ReadUInt16LittleEndian(data[4..]) != Version) return false;

        var nonce = data.Slice(16, 16).ToArray();
        var mac = data.Slice(40, 32).ToArray();
        token = new UnlockToken
        {
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]),
            TimestampUnixMs = BinaryPrimitives.ReadInt64LittleEndian(data[8..]),
            Nonce = nonce,
            State = (ProximityState)BinaryPrimitives.ReadUInt32LittleEndian(data[32..]),
            KeyIdPrefix = BinaryPrimitives.ReadUInt32LittleEndian(data[36..]),
            Mac = mac,
        };
        return true;
    }
}

/// <summary>
/// HMAC du jeton avec la clé de pipe (32 o aléatoire).
/// Ancienne dérivation HKDF depuis la clé d'appairage abandonnée : SYSTEM ne peut pas lire le DPAPI utilisateur.
/// </summary>
public static class UnlockCrypto
{
    [Obsolete("La clé de pipe est désormais aléatoire et scellée séparément ; ne plus dériver depuis l'appairage.")]
    public const string HkdfInfo = "ProximitePC-Deverrouillage-Pipe-v1";

    public static UnlockToken CreateSigned(
        ReadOnlySpan<byte> pipeKey32,
        ProximityState state,
        uint keyIdPrefix,
        long? timestampUnixMs = null,
        byte[]? nonce = null,
        ushort flags = UnlockToken.FlagRequireProche)
    {
        if (pipeKey32.Length != 32)
            throw new ArgumentException("Clé de pipe = 32 octets.", nameof(pipeKey32));

        var n = nonce ?? RandomNumberGenerator.GetBytes(16);
        if (n.Length != 16) throw new ArgumentException("nonce 16 o");
        var ts = timestampUnixMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var draft = new UnlockToken
        {
            Flags = flags,
            TimestampUnixMs = ts,
            Nonce = n,
            State = state,
            KeyIdPrefix = keyIdPrefix,
            Mac = new byte[32],
        };
        var signed = draft.ToBytes().AsSpan(0, 40).ToArray();
        return new UnlockToken
        {
            Flags = draft.Flags,
            TimestampUnixMs = draft.TimestampUnixMs,
            Nonce = draft.Nonce,
            State = draft.State,
            KeyIdPrefix = draft.KeyIdPrefix,
            Mac = HMACSHA256.HashData(pipeKey32, signed),
        };
    }

    public static bool VerifyMac(UnlockToken token, ReadOnlySpan<byte> pipeKey32)
    {
        if (pipeKey32.Length != 32) return false;
        var signed = token.ToBytes().AsSpan(0, 40).ToArray();
        var expected = HMACSHA256.HashData(pipeKey32, signed);
        return CryptographicOperations.FixedTimeEquals(expected, token.Mac);
    }
}

/// <summary>Validateur côté consommateur (fournisseur / tests).</summary>
public sealed class UnlockTokenValidator
{
    private readonly ConcurrentDictionary<string, long> _seenNonces = new();
    private readonly int _freshnessMs;
    private readonly int _nonceTtlMs;
    private readonly int _maxNonces;

    public UnlockTokenValidator(int freshnessMs = UnlockToken.FreshnessMs, int nonceTtlMs = 5000, int maxNonces = 64)
    {
        _freshnessMs = freshnessMs;
        _nonceTtlMs = nonceTtlMs;
        _maxNonces = maxNonces;
    }

    public enum RejectReason
    {
        None,
        BadFormat,
        BadMac,
        NotProche,
        Stale,
        Replay,
    }

    public bool TryAccept(
        ReadOnlySpan<byte> message,
        ReadOnlySpan<byte> pipeKey32,
        long nowUnixMs,
        out RejectReason reason)
    {
        reason = RejectReason.None;
        if (!UnlockToken.TryParse(message, out var token) || token is null)
        {
            reason = RejectReason.BadFormat;
            return false;
        }

        if (token.State != ProximityState.Proche || (token.Flags & UnlockToken.FlagRequireProche) == 0)
        {
            reason = RejectReason.NotProche;
            return false;
        }

        var delta = Math.Abs(nowUnixMs - token.TimestampUnixMs);
        if (delta > _freshnessMs)
        {
            reason = RejectReason.Stale;
            return false;
        }

        if (!UnlockCrypto.VerifyMac(token, pipeKey32))
        {
            reason = RejectReason.BadMac;
            return false;
        }

        Purge(nowUnixMs);
        var key = Convert.ToHexString(token.Nonce);
        if (!_seenNonces.TryAdd(key, nowUnixMs))
        {
            reason = RejectReason.Replay;
            return false;
        }

        TrimIfNeeded();
        return true;
    }

    private void Purge(long now)
    {
        foreach (var kv in _seenNonces)
        {
            if (now - kv.Value > _nonceTtlMs)
                _seenNonces.TryRemove(kv.Key, out _);
        }
    }

    private void TrimIfNeeded()
    {
        while (_seenNonces.Count > _maxNonces)
        {
            var oldest = _seenNonces.OrderBy(kv => kv.Value).FirstOrDefault();
            if (oldest.Key is null) break;
            _seenNonces.TryRemove(oldest.Key, out _);
        }
    }
}

/// <summary>Constantes partagées pipe / registre.</summary>
public static class UnlockConstants
{
    public const string PipeName = "ProximitePC-Deverrouillage-v1";
    public const string PipePath = @"\\.\pipe\" + PipeName;
    public const string RegistryRoot = @"SOFTWARE\ProximitePC\Deverrouillage";
    public const string Clsid = "{8F3E2A1B-9C4D-4E5F-A6B7-C8D9E0F1A2B3}";
}
