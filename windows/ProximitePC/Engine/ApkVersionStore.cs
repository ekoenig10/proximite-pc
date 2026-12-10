using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProximitePC.Engine;

/// <summary>Dernière version APK vue (hors reglages.json, aucun secret).</summary>
public sealed class ApkVersionSeenState
{
    public string Kind { get; set; } = "none"; // none | legacy | detected
    public int? VersionCode { get; set; }
    public DateTimeOffset? SeenUtc { get; set; }
}

public sealed class ApkVersionStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;
    private readonly object _lock = new();
    private ApkVersionSeenState _mem = new();

    public ApkVersionStore(string? directory = null)
    {
        var dir = directory ?? SettingsStore.DataDirectory;
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "apk-version-vue.json");
        _mem = LoadFile();
    }

    public ApkVersionSeenState Snapshot
    {
        get { lock (_lock) return Clone(_mem); }
    }

    public ApkInstalledKind Kind
    {
        get
        {
            lock (_lock)
            {
                return _mem.Kind switch
                {
                    "detected" => ApkInstalledKind.Detectee,
                    "legacy" => ApkInstalledKind.Ancienne,
                    _ => ApkInstalledKind.NonDetectee,
                };
            }
        }
    }

    public int? VersionCode
    {
        get { lock (_lock) return _mem.VersionCode; }
    }

    public void ReportDetected(int versionCode)
    {
        lock (_lock)
        {
            _mem.Kind = "detected";
            _mem.VersionCode = versionCode;
            _mem.SeenUtc = DateTimeOffset.UtcNow;
            SaveFile(_mem);
        }
    }

    public void ReportLegacy()
    {
        lock (_lock)
        {
            // Ne pas écraser une détection plus précise.
            if (_mem.Kind == "detected") return;
            _mem.Kind = "legacy";
            _mem.VersionCode = null;
            _mem.SeenUtc = DateTimeOffset.UtcNow;
            SaveFile(_mem);
        }
    }

    private ApkVersionSeenState LoadFile()
    {
        try
        {
            if (!File.Exists(_path)) return new ApkVersionSeenState();
            return JsonSerializer.Deserialize<ApkVersionSeenState>(File.ReadAllText(_path), Options)
                   ?? new ApkVersionSeenState();
        }
        catch
        {
            return new ApkVersionSeenState();
        }
    }

    private void SaveFile(ApkVersionSeenState s)
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
            File.Move(tmp, _path, overwrite: true);
        }
        catch
        {
            /* best effort — mémoire garde la valeur */
        }
    }

    private static ApkVersionSeenState Clone(ApkVersionSeenState s) => new()
    {
        Kind = s.Kind,
        VersionCode = s.VersionCode,
        SeenUtc = s.SeenUtc,
    };
}
