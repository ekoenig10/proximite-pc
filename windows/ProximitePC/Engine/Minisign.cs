using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace ProximitePC.Engine;

/// <summary>
/// Signature / vérification compatible minisign (algo « Ed », Ed25519).
/// Commentaire de confiance attendu : « {fileName} {version} » (ex. « ProximitePC.exe 1.3.0 »).
/// Format : https://jedisct1.github.io/minisign/ — clé privée hors dépôt.
/// </summary>
public static class Minisign
{
    public const string SigAlgorithm = "Ed";
    private static readonly byte[] SigAlgBytes = "Ed"u8.ToArray();
    private const int KeyIdLen = 8;
    private const int PubKeyLen = 32;
    private const int SigLen = 64;

    /// <summary>Clé publique de production (base64 du blob minisign : algo||keyId||pk).</summary>
    public static string ProductionPublicKeyBase64 => UpdateTrust.MinisignPublicKeyBase64;

    public static bool TryParsePublicKey(string pubFileOrLine, out byte[] keyId, out byte[] publicKey)
    {
        keyId = Array.Empty<byte>();
        publicKey = Array.Empty<byte>();
        var line = ExtractBase64Payload(pubFileOrLine);
        if (line is null) return false;
        byte[] raw;
        try { raw = Convert.FromBase64String(line); }
        catch { return false; }
        if (raw.Length != 2 + KeyIdLen + PubKeyLen) return false;
        if (raw[0] != (byte)'E' || raw[1] != (byte)'d') return false;
        keyId = raw.AsSpan(2, KeyIdLen).ToArray();
        publicKey = raw.AsSpan(2 + KeyIdLen, PubKeyLen).ToArray();
        return true;
    }

    public static string FormatPublicKeyFile(byte[] keyId, byte[] publicKey, string? keyIdHexComment = null)
    {
        if (keyId.Length != KeyIdLen || publicKey.Length != PubKeyLen)
            throw new ArgumentException("taille de clé invalide");
        var blob = new byte[2 + KeyIdLen + PubKeyLen];
        SigAlgBytes.CopyTo(blob, 0);
        keyId.CopyTo(blob, 2);
        publicKey.CopyTo(blob, 2 + KeyIdLen);
        var id = keyIdHexComment ?? Convert.ToHexString(keyId);
        return "untrusted comment: minisign public key " + id + "\n" +
               Convert.ToBase64String(blob) + "\n";
    }

    /// <summary>Signe un fichier ; trusted comment = « {fileName} {version} ».</summary>
    public static string SignFile(string filePath, byte[] seed32, byte[] keyId, string fileName, string version)
    {
        var data = System.IO.File.ReadAllBytes(filePath);
        return SignBytes(data, seed32, keyId, fileName, version);
    }

    public static string SignBytes(ReadOnlySpan<byte> data, byte[] seed32, byte[] keyId, string fileName, string version)
    {
        if (seed32.Length != 32) throw new ArgumentException("seed Ed25519 = 32 octets");
        if (keyId.Length != KeyIdLen) throw new ArgumentException("keyId = 8 octets");
        var trusted = $"{fileName} {version}";
        if (trusted.Length > 1024) throw new ArgumentException("commentaire trop long");

        using var key = Key.Import(SignatureAlgorithm.Ed25519, seed32, KeyBlobFormat.RawPrivateKey);
        var sig = SignatureAlgorithm.Ed25519.Sign(key, data);

        var sigBlob = new byte[2 + KeyIdLen + SigLen];
        SigAlgBytes.CopyTo(sigBlob, 0);
        keyId.CopyTo(sigBlob, 2);
        sig.CopyTo(sigBlob.AsSpan(2 + KeyIdLen));

        // Global signature : Ed25519(signature || trusted_comment) — comme minisign.
        var globalMsg = new byte[sig.Length + Encoding.UTF8.GetByteCount(trusted)];
        sig.CopyTo(globalMsg.AsSpan(0));
        Encoding.UTF8.GetBytes(trusted, globalMsg.AsSpan(sig.Length));
        var globalSig = SignatureAlgorithm.Ed25519.Sign(key, globalMsg);

        var sb = new StringBuilder();
        sb.Append("untrusted comment: signature from ProximitePC key\n");
        sb.Append(Convert.ToBase64String(sigBlob)).Append('\n');
        sb.Append("trusted comment: ").Append(trusted).Append('\n');
        sb.Append(Convert.ToBase64String(globalSig)).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// Vérifie un .minisig. Refuse si signature invalide ou si le commentaire de confiance
    /// ne contient pas exactement « {expectedFileName} {expectedVersion} ».
    /// </summary>
    public static void VerifyFile(
        string filePath,
        string minisigText,
        string publicKeyBase64OrFile,
        string expectedFileName,
        string expectedVersion)
    {
        var data = System.IO.File.ReadAllBytes(filePath);
        VerifyBytes(data, minisigText, publicKeyBase64OrFile, expectedFileName, expectedVersion);
    }

    public static void VerifyBytes(
        ReadOnlySpan<byte> data,
        string minisigText,
        string publicKeyBase64OrFile,
        string expectedFileName,
        string expectedVersion)
    {
        if (!TryParsePublicKey(publicKeyBase64OrFile, out var keyId, out var pk))
            throw new SecurityException("Clé publique minisign invalide.");

        var lines = minisigText.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 4)
            throw new SecurityException("Fichier .minisig incomplet.");

        // Ligne 0 : untrusted comment, 1 : sig blob, 2 : trusted comment, 3 : global sig
        int sigLine = lines[0].StartsWith("untrusted comment:", StringComparison.Ordinal) ? 1 : 0;
        if (sigLine + 3 > lines.Length)
            throw new SecurityException("Fichier .minisig incomplet.");

        byte[] sigBlob;
        byte[] globalSig;
        try
        {
            sigBlob = Convert.FromBase64String(lines[sigLine].Trim());
            globalSig = Convert.FromBase64String(lines[sigLine + 2].Trim());
        }
        catch (FormatException ex)
        {
            throw new SecurityException("Encodage .minisig invalide.", ex);
        }

        if (sigBlob.Length != 2 + KeyIdLen + SigLen)
            throw new SecurityException("Blob de signature minisign invalide.");
        if (sigBlob[0] != (byte)'E' || sigBlob[1] != (byte)'d')
            throw new SecurityException("Algorithme de signature non supporté (Ed requis).");
        if (globalSig.Length != SigLen)
            throw new SecurityException("Signature globale invalide.");

        var sigKeyId = sigBlob.AsSpan(2, KeyIdLen);
        if (!CryptographicOperations.FixedTimeEquals(sigKeyId, keyId))
            throw new SecurityException("Identifiant de clé minisign différent.");

        var signature = sigBlob.AsSpan(2 + KeyIdLen, SigLen);

        var trustedLine = lines[sigLine + 1];
        if (!trustedLine.StartsWith("trusted comment:", StringComparison.Ordinal))
            throw new SecurityException("Commentaire de confiance manquant.");
        var trusted = trustedLine["trusted comment:".Length..].Trim();
        var expected = $"{expectedFileName} {expectedVersion}";
        if (!string.Equals(trusted, expected, StringComparison.Ordinal))
            throw new SecurityException(
                $"Commentaire de confiance refusé (attendu « {expected} »).");

        var pub = PublicKey.Import(SignatureAlgorithm.Ed25519, pk, KeyBlobFormat.RawPublicKey);
        if (!SignatureAlgorithm.Ed25519.Verify(pub, data, signature))
            throw new SecurityException("Signature minisign du fichier invalide.");

        var globalMsg = new byte[SigLen + Encoding.UTF8.GetByteCount(trusted)];
        signature.CopyTo(globalMsg);
        Encoding.UTF8.GetBytes(trusted, globalMsg.AsSpan(SigLen));
        if (!SignatureAlgorithm.Ed25519.Verify(pub, globalMsg, globalSig))
            throw new SecurityException("Signature globale minisign invalide.");
    }

    /// <summary>Génère seed 32 + keyId 8 + clé publique 32. Ne jamais journaliser le seed.</summary>
    public static (byte[] Seed, byte[] KeyId, byte[] PublicKey) GenerateKeyPair()
    {
        using var key = Key.Create(SignatureAlgorithm.Ed25519,
            new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });
        var seed = key.Export(KeyBlobFormat.RawPrivateKey);
        var pk = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var keyId = RandomNumberGenerator.GetBytes(KeyIdLen);
        return (seed, keyId, pk);
    }

    public static string FormatSecretKeyFile(byte[] seed32, byte[] keyId)
    {
        // Format interne Proximité PC (pas le binaire chiffré minisign) : JSON minimal hors dépôt.
        // Le workflow Actions attend le même JSON dans le secret MINISIGN_SECRET_JSON.
        var payload = Convert.ToBase64String(seed32) + "." + Convert.ToBase64String(keyId);
        return payload;
    }

    public static void ParseSecretKeyPayload(string payload, out byte[] seed, out byte[] keyId)
    {
        var parts = payload.Trim().Split('.', 2);
        if (parts.Length != 2) throw new InvalidOperationException("secret minisign invalide");
        seed = Convert.FromBase64String(parts[0]);
        keyId = Convert.FromBase64String(parts[1]);
        if (seed.Length != 32 || keyId.Length != KeyIdLen)
            throw new InvalidOperationException("secret minisign : tailles invalides");
    }

    private static string? ExtractBase64Payload(string text)
    {
        text = text.Trim();
        // Une seule ligne base64, ou fichier avec commentaire.
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("untrusted comment:", StringComparison.Ordinal))
                continue;
            return line;
        }
        // Peut-être déjà le blob base64 seul.
        return text.Contains('\n') ? null : text;
    }
}

/// <summary>Constantes de confiance embarquées (clé publique uniquement).</summary>
public static class UpdateTrust
{
    /// <summary>
    /// Clé publique minisign (base64 du blob algo||keyId||pk). Générée hors dépôt
    /// (voir docs/signature-mises-a-jour.md).
    /// </summary>
    public static string MinisignPublicKeyBase64 { get; internal set; } =
        "RWReynK/TeLNqDrRaUs2aqnUTNfbTixRdCRkyz1BOf0fjsL/q0/+qYL2";
}
