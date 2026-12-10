using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace ProximitePC.Ble;

/// <summary>Une annonce recue. <see cref="Pxk"/> = section 0xFFFF 19 octets ; <see cref="ApkVersionRaw"/> = 4 octets (0xFFFE ou repli 0xFFFF).</summary>
public readonly record struct BleAdvertisement(
    ulong Address,
    short Rssi,
    byte[]? Pxk,
    double T,
    bool IsScanResponse = false,
    byte[]? ApkVersionRaw = null,
    /// <summary>Longueurs des sections manufacturer retenues (0xFFFF / 0xFFFE), sans contenu.</summary>
    int[]? ManufacturerSectionLengths = null);

/// <summary>
/// Enveloppe de BluetoothLEAdvertisementWatcher :
/// ScanningMode Active, SamplingInterval = 0 (toutes les annonces), AllowExtendedAdvertisements.
/// Pas de dedoublonnage ici : le filtre (keyId, compteur, ~40 ms) vit dans
/// <see cref="Engine.AdvertisementDeduper"/> apres authentification.
/// Redemarre automatiquement apres une erreur. Evenements sur un thread du pool.
/// </summary>
public sealed class BleWatcher : IBleAdvertisementSource
{
    private const ushort PxkCompany = 0xFFFF;
    private const ushort VersionCompany = Engine.PxkApkVersion.VersionCompanyId;

    private readonly object _lock = new();
    private BluetoothLEAdvertisementWatcher? _watcher;
    private System.Threading.Timer? _retry;
    private bool _wanted;
    private bool _disposed;

    public event Action<BleAdvertisement>? Advertisement;

    /// <summary>(ok, message) : ok=false => scanner en erreur.</summary>
    public event Action<bool, string>? StatusChanged;

    public bool IsRunning { get; private set; }
    public bool HasError { get; private set; }
    public string StatusMessage { get; private set; } = "arrêté";

    /// <summary>Compteur d'annonces brutes (toutes) depuis le demarrage du watcher.</summary>
    public long TotalReceived { get; private set; }

    /// <summary>Compteur d'annonces portant un payload constructeur 0xFFFF (candidats PXK1).</summary>
    public long TotalPxkPayloads { get; private set; }

    public void Start()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _wanted = true;
            StartInternal();
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _wanted = false;
            _retry?.Dispose();
            _retry = null;
            StopInternal();
            SetStatus(false, false, "arrêté");
        }
    }

    private void StartInternal()
    {
        if (_watcher is not null) return;
        try
        {
            var w = new BluetoothLEAdvertisementWatcher
            {
                ScanningMode = BluetoothLEScanningMode.Active,
            };
            // Toutes les annonces : aucun echantillonnage Windows.
            w.SignalStrengthFilter.SamplingInterval = TimeSpan.Zero;
            // Ne pas imposer de seuil RSSI / timeout de sortie : laisse passer les creux.
            try
            {
                w.SignalStrengthFilter.InRangeThresholdInDBm = -127;
                w.SignalStrengthFilter.OutOfRangeThresholdInDBm = -127;
                w.SignalStrengthFilter.OutOfRangeTimeout = TimeSpan.FromMilliseconds(0);
            }
            catch
            {
                // certaines builds Windows refusent des valeurs extremes
            }
            try { w.AllowExtendedAdvertisements = true; }
            catch
            {
                // API absente / non supportée : scan classique uniquement
            }

            // Pas de filtre AdvertisementFilter : on recoit tout, on extrait 0xFFFF.
            w.Received += OnReceived;
            w.Stopped += OnStopped;
            w.Start();
            _watcher = w;
            SetStatus(true, false, "scanner actif (Active, SamplingInterval=0)");
        }
        catch (Exception ex)
        {
            _watcher = null;
            SetStatus(false, true, "scanner BLE indisponible : " + Short(ex.Message));
            ScheduleRetry();
        }
    }

    private void StopInternal()
    {
        var w = _watcher;
        _watcher = null;
        if (w is null) return;
        try
        {
            w.Received -= OnReceived;
            w.Stopped -= OnStopped;
            if (w.Status is BluetoothLEAdvertisementWatcherStatus.Started or BluetoothLEAdvertisementWatcherStatus.Created)
                w.Stop();
        }
        catch
        {
            // ignore
        }
    }

    private void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        try
        {
            TotalReceived++;
            var sections = new List<(ushort, byte[])>();
            var lengths = new List<int>();
            // 0xFFFF = PXK1 (et repli version 1.6.0) ; 0xFFFE = version APK ≥ 1.6.1
            foreach (var md in args.Advertisement.ManufacturerData)
            {
                if (md.CompanyId != PxkCompany && md.CompanyId != VersionCompany) continue;
                var buf = md.Data;
                var bytes = new byte[buf.Length];
                using (var reader = DataReader.FromBuffer(buf))
                    reader.ReadBytes(bytes);
                sections.Add((md.CompanyId, bytes));
                lengths.Add(bytes.Length);
            }
            Engine.PxkApkVersion.ExtractSections(sections, out var pxk, out var versionRaw);
            if (pxk is not null) TotalPxkPayloads++;
            bool scanRsp = false;
            try { scanRsp = args.IsScanResponse; }
            catch { /* API absente sur builds anciennes */ }
            Advertisement?.Invoke(new BleAdvertisement(
                args.BluetoothAddress,
                args.RawSignalStrengthInDBm,
                pxk,
                Engine.MonoClock.Now,
                scanRsp,
                versionRaw,
                lengths.Count > 0 ? lengths.ToArray() : null));
        }
        catch
        {
            // une annonce illisible ne doit jamais arreter le scan
        }
    }

    private void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(sender, _watcher)) return;
            StopInternal();
            if (!_wanted) return;
            SetStatus(false, true, "scanner arrêté (" + args.Error + ")");
            ScheduleRetry();
        }
    }

    private void ScheduleRetry()
    {
        if (!_wanted || _disposed) return;
        _retry?.Dispose();
        _retry = new System.Threading.Timer(_ =>
        {
            lock (_lock)
            {
                if (_wanted && !_disposed) StartInternal();
            }
        }, null, TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
    }

    private void SetStatus(bool running, bool error, string message)
    {
        IsRunning = running;
        HasError = error;
        StatusMessage = message;
        StatusChanged?.Invoke(!error, message);
    }

    private static string Short(string s) => s.Length > 100 ? s[..100] : s;

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _wanted = false;
            _retry?.Dispose();
            StopInternal();
        }
    }
}
