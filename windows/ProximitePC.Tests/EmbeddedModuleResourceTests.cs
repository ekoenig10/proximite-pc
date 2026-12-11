using System.Reflection;
using ProximitePC.Services.Deverrouillage;
using Xunit;

namespace ProximitePC.Tests;

public class EmbeddedModuleResourceTests
{
    [Fact]
    public void Metadonnees_version_et_sha_presents()
    {
        Assert.False(string.IsNullOrWhiteSpace(ModuleEmbeddedResource.Version));
        Assert.Equal(64, ModuleEmbeddedResource.ExpectedSha256Hex.Length);
        Assert.Equal("ProximitePC.Embedded.ProximiteDeverrouillageProvider.dll",
            ModuleEmbeddedResource.ResourceName);
    }

    [Fact]
    public void Ressource_embarquee_presente_et_sha_coherent()
    {
        var asm = typeof(ModuleEmbeddedResource).Assembly;
        var names = asm.GetManifestResourceNames();
        Assert.Contains(ModuleEmbeddedResource.ResourceName, names);

        var bytes = ModuleEmbeddedResource.LoadAndVerify(asm);
        Assert.True(bytes.Length > 1024);
        Assert.Equal(ModuleEmbeddedResource.ExpectedSha256Hex, ModuleInstallPlanner.Sha256Hex(bytes));
    }
}
