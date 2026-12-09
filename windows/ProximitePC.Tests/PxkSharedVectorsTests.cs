using System.Text.Json;
using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class PxkSharedVectorsTests
{
    private static string VectorsPath
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                var p = Path.Combine(dir.FullName, "testdata", "pxk1-vectors.json");
                if (File.Exists(p)) return p;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("testdata/pxk1-vectors.json introuvable");
        }
    }

    [Fact]
    public void Vecteurs_partages_correspondent_au_HMAC_CSharp()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(VectorsPath));
        foreach (var v in doc.RootElement.GetProperty("vectors").EnumerateArray())
        {
            var key = Convert.FromHexString(v.GetProperty("keyHex").GetString()!);
            var counter = v.GetProperty("counter").GetInt64();
            var tagHex = v.GetProperty("tagHex").GetString()!;
            var payloadHex = v.GetProperty("payloadHex").GetString()!;

            var tag = PxkVerifier.ComputeTag(key, counter);
            Assert.Equal(tagHex, Convert.ToHexString(tag).ToLowerInvariant());
            Assert.Equal(payloadHex, Convert.ToHexString(PxkVerifier.BuildPayload(key, counter)).ToLowerInvariant());
        }
    }
}
