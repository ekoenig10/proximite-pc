using System.IO.Pipes;
using System.Security.Cryptography;
using ProximiteDeverrouillage.Bridge;
using ProximiteDeverrouillage.Protocol;
using ProximiteDeverrouillage.Seal;
using ProximitePC.Engine;
using ProximitePC.Services;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>Sérialise les tests qui surchargent <see cref="PipeKeySealer.UserBlobPathOverride"/>.</summary>
[CollectionDefinition("PipeKeyUserBlob", DisableParallelization = true)]
public sealed class PipeKeyUserBlobCollection : ICollectionFixture<object> { }

/// <summary>
/// Rechargement de la clé de pipe après rescellement (bug 1.6.5 : serveur restait sur l'ancienne clé).
/// Pipes uniques + dossiers temporaires — jamais ProgramData ni vrai %APPDATA%.
/// </summary>
[Collection("PipeKeyUserBlob")]
public class PipeKeyReloadTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _prevOverride;

    public PipeKeyReloadTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ProximitePC-pipe-reload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _prevOverride = PipeKeySealer.UserBlobPathOverride ?? "";
        PipeKeySealer.UserBlobPathOverride = Path.Combine(_tempDir, "cle-pipe.dpapi");
    }

    public void Dispose()
    {
        PipeKeySealer.UserBlobPathOverride = string.IsNullOrEmpty(_prevOverride) ? null : _prevOverride;
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { /* ignore */ }
    }

    private static string IsolatedPipeName() =>
        "ProximitePC-Deverrouillage-test-" + Guid.NewGuid().ToString("N");

    private static ProximitySettings SettingsOn() => new()
    {
        DeverrouillageAutomatiqueExperimental = true,
    };

    private static void SealUserKey(byte[] key32)
    {
        PipeKeySealer.SealForUser(key32);
    }

    private static async Task<byte[]?> ReadTokenAsync(string pipeName, int timeoutMs = 2000)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.In);
        await client.ConnectAsync(timeoutMs);
        var buf = new byte[UnlockToken.Size];
        using var cts = new CancellationTokenSource(400);
        try
        {
            int read = await client.ReadAsync(buf.AsMemory(0, buf.Length), cts.Token);
            if (read == 0) return null;
            if (read != UnlockToken.Size) return null;
            return buf;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    [Fact]
    public async Task Apres_rescellement_nouvelle_cle_valide_ancienne_refusee()
    {
        var pipeName = IsolatedPipeName();
        var journalDir = Path.Combine(_tempDir, "journaux");
        using var journal = new Journal(journalDir);

        var key1 = RandomNumberGenerator.GetBytes(32);
        var key2 = RandomNumberGenerator.GetBytes(32);
        try
        {
            SealUserKey(key1);
            await using var host = new DeverrouillageHost(journal, pipeName, () => true);
            host.ApplySettings(SettingsOn());
            Assert.True(host.IsRunning);

            host.NotifyProcheFrais();
            await Task.Delay(80);
            var payload1 = await ReadTokenAsync(pipeName);
            Assert.NotNull(payload1);
            var v = new UnlockTokenValidator();
            Assert.True(v.TryAccept(payload1, key1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out _),
                "jeton doit être signé avec la clé initiale");

            SealUserKey(key2);
            host.ReloadPipeKeyAfterMaterialChange();
            Assert.True(host.IsRunning);

            host.NotifyProcheFrais();
            await Task.Delay(80);
            var payload2 = await ReadTokenAsync(pipeName);
            Assert.NotNull(payload2);
            Assert.True(v.TryAccept(payload2, key2, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out _),
                "après rescellement : HMAC avec la NOUVELLE clé");
            Assert.False(v.TryAccept(payload2, key1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out var bad),
                "l'ancienne clé ne doit plus valider");
            Assert.Equal(UnlockTokenValidator.RejectReason.BadMac, bad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key1);
            CryptographicOperations.ZeroMemory(key2);
        }
    }

    [Fact]
    public async Task Changement_fichier_detecte_au_NotifyProche_sans_appel_Reload_explicite()
    {
        var pipeName = IsolatedPipeName();
        var journalDir = Path.Combine(_tempDir, "journaux-fp");
        using var journal = new Journal(journalDir);

        var key1 = RandomNumberGenerator.GetBytes(32);
        var key2 = RandomNumberGenerator.GetBytes(32);
        try
        {
            SealUserKey(key1);
            await using var host = new DeverrouillageHost(journal, pipeName, () => true);
            host.ApplySettings(SettingsOn());
            Assert.True(host.IsRunning);

            SealUserKey(key2);
            // Pas de Reload explicite : fingerprint au NotifyProche.
            host.NotifyProcheFrais();
            await Task.Delay(100);
            var payload = await ReadTokenAsync(pipeName);
            Assert.NotNull(payload);
            var v = new UnlockTokenValidator();
            Assert.True(v.TryAccept(payload, key2, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out _));
            Assert.False(v.TryAccept(payload, key1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out _));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key1);
            CryptographicOperations.ZeroMemory(key2);
        }
    }

    [Fact]
    public async Task Revocation_arrete_le_serveur()
    {
        var pipeName = IsolatedPipeName();
        var journalDir = Path.Combine(_tempDir, "journaux-rev");
        using var journal = new Journal(journalDir);

        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            SealUserKey(key);
            await using var host = new DeverrouillageHost(journal, pipeName, () => true);
            host.ApplySettings(SettingsOn());
            Assert.True(host.IsRunning);

            File.Delete(PipeKeySealer.UserBlobPath);
            host.ReloadPipeKeyAfterMaterialChange();
            Assert.False(host.IsRunning);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    [Fact]
    public async Task Pas_de_double_serveur_apres_reload()
    {
        var pipeName = IsolatedPipeName();
        var journalDir = Path.Combine(_tempDir, "journaux-dbl");
        using var journal = new Journal(journalDir);

        var key1 = RandomNumberGenerator.GetBytes(32);
        var key2 = RandomNumberGenerator.GetBytes(32);
        try
        {
            SealUserKey(key1);
            await using var host = new DeverrouillageHost(journal, pipeName, () => true);
            host.ApplySettings(SettingsOn());
            Assert.True(host.IsRunning);

            SealUserKey(key2);
            host.ReloadPipeKeyAfterMaterialChange();
            host.ReloadPipeKeyAfterMaterialChange();
            Assert.True(host.IsRunning);

            // Un second serveur sur le même pipe unique échouerait à l'accept ;
            // on vérifie qu'un client unique obtient bien un jeton (instance unique).
            host.NotifyProcheFrais();
            await Task.Delay(80);
            var payload = await ReadTokenAsync(pipeName);
            Assert.NotNull(payload);
            var v = new UnlockTokenValidator();
            Assert.True(v.TryAccept(payload, key2, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out _));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key1);
            CryptographicOperations.ZeroMemory(key2);
        }
    }

    [Fact]
    public async Task Diag_refuse_proche_frais_sans_secret()
    {
        var pipeName = IsolatedPipeName();
        var diags = new List<string>();
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            await using var server = new UnlockPipeServer(
                key,
                isSessionLocked: () => true,
                pipeName: pipeName,
                diagnose: diags.Add);
            server.Start();
            // Pas de NotifyProche → refus
            await Task.Delay(80);
            using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.In))
            {
                await client.ConnectAsync(2000);
                var buf = new byte[UnlockToken.Size];
                using var cts = new CancellationTokenSource(300);
                try { await client.ReadAsync(buf.AsMemory(0, buf.Length), cts.Token); }
                catch (OperationCanceledException) { /* attendu */ }
            }
            await Task.Delay(50);
            Assert.Contains(diags, d => d.Contains("pas de PROCHE frais", StringComparison.Ordinal));
            Assert.DoesNotContain(diags, d => d.Length == 64); // pas de hex de clé
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
