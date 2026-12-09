using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NSec.Cryptography;

// Génère une paire Ed25519 hors dépôt. N'écrit JAMAIS la clé privée sur stdout.
// Usage : dotnet run -- <dossier-privé> <chemin-Minisign.cs-ou-UpdateTrust> [chemin-MinisignKeys.kt]

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: GenMinisignKeys <dossier-prive> <fichier-cs-UpdateTrust> [MinisignKeys.kt]");
    return 1;
}

var privateDir = Path.GetFullPath(args[0]);
var trustCs = Path.GetFullPath(args[1]);
var trustKt = args.Length >= 3 ? Path.GetFullPath(args[2]) : null;

Directory.CreateDirectory(privateDir);

using var key = Key.Create(SignatureAlgorithm.Ed25519,
    new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });
var seed = key.Export(KeyBlobFormat.RawPrivateKey);
var pk = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
var keyId = RandomNumberGenerator.GetBytes(8);

var secretPayload = Convert.ToBase64String(seed) + "." + Convert.ToBase64String(keyId);
var secretPath = Path.Combine(privateDir, "minisign.key");
var pubPath = Path.Combine(privateDir, "minisign.pub");

File.WriteAllText(secretPath, secretPayload + Environment.NewLine, Encoding.ASCII);
CryptographicOperations.ZeroMemory(seed);

var blob = new byte[2 + 8 + 32];
blob[0] = (byte)'E';
blob[1] = (byte)'d';
keyId.CopyTo(blob, 2);
pk.CopyTo(blob, 10);
var pubB64 = Convert.ToBase64String(blob);
var pubFile =
    "untrusted comment: minisign public key " + Convert.ToHexString(keyId) + "\n" +
    pubB64 + "\n";
File.WriteAllText(pubPath, pubFile, Encoding.ASCII);

PatchCs(trustCs, pubB64);
if (trustKt is not null) PatchKt(trustKt, pubB64);

Console.WriteLine("public_key_base64=" + pubB64);
Console.WriteLine("public_key_file=" + pubPath);
Console.WriteLine("secret_key_file_written=yes (contenu non affiché)");
Console.WriteLine("OK");
return 0;

static void PatchCs(string path, string pubB64)
{
    var text = File.ReadAllText(path);
    var updated = Regex.Replace(
        text,
        @"MinisignPublicKeyBase64\s*\{\s*get;\s*internal\s*set;\s*\}\s*=\s*""[^""]*"";",
        "MinisignPublicKeyBase64 { get; internal set; } =\n        \"" + pubB64 + "\";",
        RegexOptions.Singleline);
    if (updated == text)
        throw new InvalidOperationException("impossible de patcher UpdateTrust dans " + path);
    File.WriteAllText(path, updated);
}

static void PatchKt(string path, string pubB64)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var content =
        "package fr.koenig.proxkey\n\n" +
        "/** Clé publique minisign embarquée (blob base64 algo||keyId||pk). */\n" +
        "object MinisignKeys {\n" +
        "    const val PUBLIC_KEY_BASE64 = \"" + pubB64 + "\"\n" +
        "}\n";
    File.WriteAllText(path, content);
}
