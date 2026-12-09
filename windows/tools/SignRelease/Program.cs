using ProximitePC.Engine;

// Signe un fichier : SignRelease <fichier> <nom-affiche> <version> [secret-file-ou-env]
// Secret : variable MINISIGN_SECRET_JSON, ou fichier passé en 4e argument, ou stdin.
// N'écrit jamais le secret sur stdout.

if (args.Length < 3)
{
    Console.Error.WriteLine("usage: SignRelease <fichier> <nom> <version> [secret.file]");
    return 1;
}

var file = Path.GetFullPath(args[0]);
var name = args[1];
var version = args[2];
var secret = Environment.GetEnvironmentVariable("MINISIGN_SECRET_JSON");
if (args.Length >= 4 && File.Exists(args[3]))
    secret = File.ReadAllText(args[3]).Trim();
if (string.IsNullOrWhiteSpace(secret))
{
    Console.Error.WriteLine("secret manquant (MINISIGN_SECRET_JSON ou fichier)");
    return 2;
}

Minisign.ParseSecretKeyPayload(secret, out var seed, out var keyId);
var sig = Minisign.SignFile(file, seed, keyId, name, version);
CryptographicOperationsZero(seed);
var outPath = file + ".minisig";
File.WriteAllText(outPath, sig);
Console.WriteLine("signed=" + outPath);
return 0;

static void CryptographicOperationsZero(byte[] b)
{
    System.Security.Cryptography.CryptographicOperations.ZeroMemory(b);
}
