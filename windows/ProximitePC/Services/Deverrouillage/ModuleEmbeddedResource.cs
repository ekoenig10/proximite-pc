using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>Extrait la DLL provider embarquée et vérifie son SHA-256.</summary>
public static class ModuleEmbeddedResource
{
    public static string Version => EmbeddedModuleMetadata.Version;
    public static string ExpectedSha256Hex => EmbeddedModuleMetadata.Sha256Hex;
    public static string ResourceName => EmbeddedModuleMetadata.ResourceName;
    public static string FileName => EmbeddedModuleMetadata.FileName;

    public static byte[] LoadDllBytes(Assembly? assembly = null)
    {
        assembly ??= Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                "Ressource module absente : " + ResourceName +
                ". Rebuild avec windows/module-deverrouillage/tools/build-cpp.ps1.");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    public static byte[] LoadAndVerify(Assembly? assembly = null)
    {
        var bytes = LoadDllBytes(assembly);
        var got = ModuleInstallPlanner.Sha256Hex(bytes);
        if (!string.Equals(got, ExpectedSha256Hex, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException(
                "SHA-256 de la DLL embarquée incohérent (embarqué≠métadonnée).");
        return bytes;
    }

    public static void ExtractTo(string destPath, Assembly? assembly = null)
    {
        var bytes = LoadAndVerify(assembly);
        var dir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllBytes(destPath, bytes);
        File.WriteAllText(destPath + ".sha256", ExpectedSha256Hex);
    }
}
