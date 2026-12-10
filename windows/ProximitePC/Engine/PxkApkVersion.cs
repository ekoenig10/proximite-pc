using System.Security.Cryptography;

namespace ProximitePC.Engine;

/// <summary>
/// Section version APK dans la scan response (4 octets constructeur 0xFFFF) :
/// versionCode uint16 BE + marque HMAC-SHA256(clé, "PXKV"||compteur||versionCode)[:2].
/// </summary>
public static class PxkApkVersion
{
    private static readonly byte[] Domaine = "PXKV"u8.ToArray();

    public const int DataLength = 4;

    public static string NameFromCode(int versionCode) =>
        $"{versionCode / 10000}.{(versionCode / 100) % 100}.{versionCode % 100}";

    public static byte[] ComputeMark(byte[] key, long counter, int versionCode)
    {
        if (key.Length != 32) throw new ArgumentException("Clé de 32 octets attendue.", nameof(key));
        if (versionCode is < 0 or > 0xFFFF) throw new ArgumentOutOfRangeException(nameof(versionCode));
        Span<byte> msg = stackalloc byte[10];
        Domaine.CopyTo(msg);
        msg[4] = (byte)(counter >> 24);
        msg[5] = (byte)(counter >> 16);
        msg[6] = (byte)(counter >> 8);
        msg[7] = (byte)counter;
        msg[8] = (byte)(versionCode >> 8);
        msg[9] = (byte)versionCode;
        return HMACSHA256.HashData(key, msg).AsSpan(0, 2).ToArray();
    }

    public static byte[] BuildData(byte[] key, long counter, int versionCode)
    {
        var mark = ComputeMark(key, counter, versionCode);
        return [(byte)(versionCode >> 8), (byte)versionCode, mark[0], mark[1]];
    }

    public static bool TryParse(ReadOnlySpan<byte> data, byte[] key, long counter, out int versionCode)
    {
        versionCode = 0;
        if (data.Length != DataLength || key.Length != 32) return false;
        int code = (data[0] << 8) | data[1];
        var expected = ComputeMark(key, counter, code);
        if (!CryptographicOperations.FixedTimeEquals(expected, data.Slice(2, 2)))
            return false;
        versionCode = code;
        return true;
    }

    /// <summary>Extrait PXK1 (19) et version (4) depuis une liste de blocs manufacturer 0xFFFF.</summary>
    public static void ExtractSections(IEnumerable<byte[]> sections, out byte[]? pxk1, out byte[]? versionRaw)
    {
        pxk1 = null;
        versionRaw = null;
        foreach (var bytes in sections)
        {
            if (bytes.Length == PxkVerifier.PayloadLength && pxk1 is null)
                pxk1 = bytes;
            else if (bytes.Length == DataLength && versionRaw is null)
                versionRaw = bytes;
            else if (bytes.Length == PxkVerifier.PayloadLength + DataLength)
            {
                // Repli si Windows concatène les deux sections 0xFFFF.
                pxk1 ??= bytes.AsSpan(0, PxkVerifier.PayloadLength).ToArray();
                versionRaw ??= bytes.AsSpan(PxkVerifier.PayloadLength, DataLength).ToArray();
            }
        }
    }
}
