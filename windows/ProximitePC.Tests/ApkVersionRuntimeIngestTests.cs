using ProximitePC.Ble;
using ProximitePC.Engine;
using ProximitePC.Services;
using ProximitePC.Tests.Ble;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>Ingest version APK via ProximityRuntime (dossiers temporaires uniquement).</summary>
public class ApkVersionRuntimeIngestTests : IDisposable
{
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pxk-apk-ingest-" + Guid.NewGuid().ToString("N"));
    private readonly ReplayBleAdvertisementSource _ble = new();
    private readonly Journal _journal;
    private readonly ApkVersionStore _store;
    private readonly ProximityRuntime _rt;
    private readonly long _counter;

    public ApkVersionRuntimeIngestTests()
    {
        Directory.CreateDirectory(_dir);
        _journal = new Journal(Path.Combine(_dir, "journaux")) { MinimumLevel = LogLevel.Detailed };
        _store = new ApkVersionStore(_dir);
        _counter = PxkVerifier.CurrentCounter(DateTimeOffset.UtcNow);
        _rt = new ProximityRuntime(_ble, _journal, new ProximitySettings(), new PxkVerifier(Key), _store);
    }

    public void Dispose()
    {
        _journal.Dispose();
        _ble.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private void EmitAuthPxk(ulong addr, bool scanRsp, byte[]? version = null)
    {
        var pxk = PxkVerifier.BuildPayload(Key, _counter);
        _ble.Emit(new BleAdvertisement(addr, -60, pxk, MonoClock.Now, scanRsp, version));
    }

    [Fact]
    public void Scan_response_complete_pxk1_plus_version_0xFFFE_detectee_10601()
    {
        var ver = PxkApkVersion.BuildData(Key, _counter, 10601);
        // Simulate ExtractSections output (BleWatcher would set ApkVersionRaw from 0xFFFE)
        EmitAuthPxk(0x2DB589AD, scanRsp: true, version: ver);
        Assert.Equal(ApkInstalledKind.Detectee, _store.Kind);
        Assert.Equal(10601, _store.VersionCode);
    }

    [Fact]
    public void Ancienne_apk_pxk1_seul_en_scan_response_ancienne()
    {
        EmitAuthPxk(0xCD267907, scanRsp: true, version: null);
        Assert.Equal(ApkInstalledKind.Ancienne, _store.Kind);
        Assert.Null(_store.VersionCode);
    }

    [Fact]
    public void Apk_1_6_0_version_seule_sous_0xFFFF_apres_auth_detectee_10600()
    {
        ulong addr = 0x2DB589AD;
        EmitAuthPxk(addr, scanRsp: false, version: null); // annonce principale
        var ver = PxkApkVersion.BuildData(Key, _counter, 10600);
        int rejectsBefore = _rt.Verifier.Rejects;
        _ble.Emit(new BleAdvertisement(addr, -55, null, MonoClock.Now, IsScanResponse: true, ApkVersionRaw: ver));
        Assert.Equal(ApkInstalledKind.Detectee, _store.Kind);
        Assert.Equal(10600, _store.VersionCode);
        Assert.Equal(rejectsBefore, _rt.Verifier.Rejects); // pas d'incrément via ce chemin
    }

    [Fact]
    public void Version_seule_adresse_inconnue_ignoree()
    {
        var ver = PxkApkVersion.BuildData(Key, _counter, 10600);
        _ble.Emit(new BleAdvertisement(0xDEAD, -50, null, MonoClock.Now, true, ver));
        Assert.Equal(ApkInstalledKind.NonDetectee, _store.Kind);
    }

    [Fact]
    public void Version_seule_marque_invalide_ignoree()
    {
        ulong addr = 1;
        EmitAuthPxk(addr, scanRsp: false);
        var ver = PxkApkVersion.BuildData(Key, _counter, 10600);
        ver[3] ^= 0xFF;
        _ble.Emit(new BleAdvertisement(addr, -50, null, MonoClock.Now, true, ver));
        Assert.NotEqual(ApkInstalledKind.Detectee, _store.Kind);
    }

    [Fact]
    public void Pxk1_annonce_principale_seule_ne_change_pas_legacy()
    {
        EmitAuthPxk(0xAAA, scanRsp: false, version: null);
        Assert.Equal(ApkInstalledKind.NonDetectee, _store.Kind);
    }

    [Fact]
    public void Extract_sections_0xFFFE()
    {
        var pxk = PxkVerifier.BuildPayload(Key, 1000);
        var ver = PxkApkVersion.BuildData(Key, 1000, 10601);
        PxkApkVersion.ExtractSections(
            new[] { ((ushort)0xFFFF, pxk), (PxkApkVersion.VersionCompanyId, ver) },
            out var p, out var v);
        Assert.Equal(19, p!.Length);
        Assert.Equal(4, v!.Length);
        Assert.True(PxkApkVersion.TryParse(v, Key, 1000, out var code));
        Assert.Equal(10601, code);
    }
}
