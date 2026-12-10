using System.Security.Cryptography;

namespace ProximitePC.Engine;

/// <summary>
/// Section version APK dans la scan response (4 octets) :
/// versionCode uint16 BE + marque HMAC-SHA256(clé, "PXKV"||compteur||versionCode)[:2].
/// Company ID dédié <see cref="VersionCompanyId"/> (0xFFFE) depuis APK 1.6.1 ;
/// repli 0xFFFF (bug APK 1.6.0 / concat 23 o).
/// </summary>
public static class PxkApkVersion
{
    private static readonly byte[] Domaine = "PXKV"u8.ToArray();

    public const int DataLength = 4;
    /// <summary>Company ID section version (distinct de PXK1 0xFFFF — SparseArray Android).</summary>
    public const ushort VersionCompanyId = 0xFFFE;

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

    /// <summary>
    /// Essaie LastCounter-1, LastCounter, LastCounter+1 (marque version informative).
    /// </summary>
    public static bool TryParseNearCounter(
        ReadOnlySpan<byte> data, byte[] key, long centerCounter, out int versionCode, out long matchedCounter)
    {
        versionCode = 0;
        matchedCounter = 0;
        if (centerCounter < 0) return false;
        for (long delta = -1; delta <= 1; delta++)
        {
            long c = centerCounter + delta;
            if (c < 0) continue;
            if (TryParse(data, key, c, out versionCode))
            {
                matchedCounter = c;
                return true;
            }
        }
        return false;
    }

    /// <summary>Repli : sections sans company ID (toutes traitées comme 0xFFFF).</summary>
    public static void ExtractSections(IEnumerable<byte[]> sections, out byte[]? pxk1, out byte[]? versionRaw)
    {
        ExtractSections(
            sections.Select(b => ((ushort)PxkVerifier.CompanyId, b)),
            out pxk1,
            out versionRaw);
    }

    /// <summary>
    /// PXK1 = section 0xFFFF de 19 octets ; version = 4 octets sous 0xFFFE (1.6.1)
    /// ou sous 0xFFFF (repli 1.6.0) ; concat 23 sous 0xFFFF tolérée.
    /// </summary>
    public static void ExtractSections(
        IEnumerable<(ushort CompanyId, byte[] Data)> sections,
        out byte[]? pxk1,
        out byte[]? versionRaw)
    {
        pxk1 = null;
        versionRaw = null;
        foreach (var (companyId, bytes) in sections)
        {
            if (companyId == VersionCompanyId)
            {
                if (bytes.Length == DataLength && versionRaw is null)
                    versionRaw = bytes;
                continue;
            }

            if (companyId != PxkVerifier.CompanyId) continue;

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
