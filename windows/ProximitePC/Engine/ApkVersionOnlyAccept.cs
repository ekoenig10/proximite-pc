namespace ProximitePC.Engine;

/// <summary>
/// Acceptation d'une trame « version seule » (APK 1.6.0 bug : scan response = 4 o sous 0xFFFF sans PXK1).
/// Pure / testable : adresse récemment authentifiée + marque valide ±1 compteur.
/// </summary>
public static class ApkVersionOnlyAccept
{
    public const double AuthAddressTtlSec = 60;

    public enum Result
    {
        NotVersionOnly,
        IgnoredUnknownAddress,
        IgnoredInvalidMark,
        Detected,
    }

    public readonly record struct AuthMemory(ulong Address, double AuthMonoT, long Counter);

    public static bool IsFresh(AuthMemory? mem, ulong address, double nowMono) =>
        mem is { } m
        && m.Address == address
        && nowMono - m.AuthMonoT <= AuthAddressTtlSec
        && m.Counter >= 0;

    /// <summary>
    /// [versionRaw] présent, pas de PXK1, scan response.
    /// Ne jamais traiter comme legacy. Ne touche pas au compteur de rejets PXK1.
    /// [tryParseNear] : marque valide pour LastCounter±1 → versionCode, sinon null.
    /// </summary>
    public static Result TryAccept(
        bool isScanResponse,
        byte[]? pxk,
        byte[]? versionRaw,
        ulong address,
        double nowMono,
        AuthMemory? lastAuth,
        Func<byte[], int?> tryParseNear,
        out int versionCode,
        out string detail)
    {
        versionCode = 0;
        detail = "";
        if (pxk is not null || versionRaw is null || versionRaw.Length != PxkApkVersion.DataLength)
            return Result.NotVersionOnly;
        if (!isScanResponse)
        {
            detail = "pas scanRsp";
            return Result.NotVersionOnly;
        }

        if (!IsFresh(lastAuth, address, nowMono))
        {
            detail = "adresse inconnue";
            return Result.IgnoredUnknownAddress;
        }

        var code = tryParseNear(versionRaw);
        if (code is int ok)
        {
            versionCode = ok;
            detail = "marque OK";
            return Result.Detected;
        }

        detail = "marque invalide";
        return Result.IgnoredInvalidMark;
    }
}
