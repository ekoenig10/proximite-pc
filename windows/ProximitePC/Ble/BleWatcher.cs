using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace ProximitePC.Ble;

/// <summary>Une annonce recue. <see cref="Pxk"/> est renseigne si elle contient des donnees constructeur 0xFFFF.</summary>
public readonly record struct BleAdvertisement(ulong Address, short Rssi, byte[]? Pxk, double T);

/// <summary>
/// Enveloppe de BluetoothLEAdvertisementWatcher : scan ACTIF, toutes les annonces
/// (SignalStrengthFilter.SamplingInterval = 0). Redemarre automatiquement apres une erreur.
/// Les evenements sont leves sur un thread du pool.
/// </summary>
public sealed class BleWatcher : IDisposable
{
    private const ushort PxkCompany = 0xFFFF;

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
            // Toutes les annonces, sans echantillonnage
            w.SignalStrengthFilter.SamplingInterval = TimeSpan.Zero;
            w.Received += OnReceived;
            w.Stopped += OnStopped;
            w.Start();
            _watcher = w;
            SetStatus(true, false, "scanner actif");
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
            byte[]? pxk = null;
            foreach (var md in args.Advertisement.ManufacturerData)
            {
                if (md.CompanyId != PxkCompany) continue;
                var buf = md.Data;
                var bytes = new byte[buf.Length];
                using (var reader = DataReader.FromBuffer(buf))
                    reader.ReadBytes(bytes);
                pxk = bytes;
                break;
            }
            Advertisement?.Invoke(new BleAdvertisement(args.BluetoothAddress, args.RawSignalStrengthInDBm, pxk,
                Engine.MonoClock.Now));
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
