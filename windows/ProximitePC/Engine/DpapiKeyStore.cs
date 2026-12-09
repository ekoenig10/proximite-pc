using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ProximitePC.Engine;

/// <summary>
/// Cle d'appairage (32 octets) protegee par DPAPI, portee utilisateur courant.
/// Compatible avec les scripts Python (CryptProtectData, meme entropie, meme fichier).
/// La cle n'est jamais journalisee ni ecrite en clair.
/// </summary>
public static class DpapiKeyStore
{
    public const int KeyLength = 32;

    private static readonly byte[] Entropy = Encoding.ASCII.GetBytes("PXK1-ble-proximite-FICE26V");

    public static string DefaultPath => Path.Combine(SettingsStore.DataDirectory, "cle-telephone.dpapi");

    public static bool Exists(string? path = null) => File.Exists(path ?? DefaultPath);

    public static byte[] GenerateKey() => RandomNumberGenerator.GetBytes(KeyLength);

    public static void Save(byte[] key, string? path = null)
    {
        if (key.Length != KeyLength) throw new ArgumentException("Clé de 32 octets attendue.", nameof(key));
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var blob = ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, blob);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Charge la cle ; null si absente, illisible (autre utilisateur) ou de mauvaise taille.</summary>
    public static byte[]? Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return null;
            var key = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            return key.Length == KeyLength ? key : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Texte du QR d'appairage : PXK1:&lt;base64url sans padding&gt;.</summary>
    public static string ToPairingText(byte[] key) =>
        "PXK1:" + Convert.ToBase64String(key).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Cle en hexadecimal (saisie manuelle sur le telephone).</summary>
    public static string ToHex(byte[] key) => Convert.ToHexString(key).ToLowerInvariant();
}
