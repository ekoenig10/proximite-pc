using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Channels;

namespace ProximitePC.Engine;

public enum LogLevel
{
    Info = 0,
    /// <summary>Journal forensic complet (défaut 1.2.3).</summary>
    Detailed = 1,
    /// <summary>Alias historique de Detailed (reglages.json « Debug »).</summary>
#pragma warning disable CA1069 // même valeur volontaire pour compat réglages
    Debug = 1,
#pragma warning restore CA1069
}

public enum LogCategory
{
    Ble,
    Filtre,
    Fsm,
    Ui,
    Sys,
    Err,
    Graph,
}

/// <summary>
/// Journal rotatif dans %APPDATA%\ble-proximite\journaux\.
/// Niveaux info/détaillé ; écriture asynchrone bufferisée ; rotation 30 × 2 Mo ; export CSV.
/// Ne contient jamais la clé d'appairage ni le HMAC complet.
/// </summary>
public sealed class Journal : IDisposable
{
    public const long MaxFileBytes = 2_000_000;
    public const int MaxFiles = 30;
    public const string FilePrefix = "proximite";
    public const int MaxPendingLines = 50_000;

    private readonly object _metaLock = new();
    private readonly string _directory;
    private string _currentPath;
    private LogLevel _minLevel = LogLevel.Detailed;
    private readonly Channel<string> _queue;
    private readonly Thread _writer;
    private readonly ConcurrentQueue<ManualResetEventSlim> _flushWaiters = new();
    private volatile bool _disposed;
    private long _dropped;

    /// <summary>Sentinelle FIFO : traitée après les lignes précédentes, réveille Flush.</summary>
    private const string FlushSentinel = "\u0001__PXK_JOURNAL_FLUSH__";

    public Journal(string? directory = null)
    {
        _directory = directory ?? DefaultDirectory;
        Directory.CreateDirectory(_directory);
        _currentPath = Path.Combine(_directory, FilePrefix + ".log");
        if (directory is null ||
            string.Equals(Path.GetFullPath(_directory), Path.GetFullPath(DefaultDirectory), StringComparison.OrdinalIgnoreCase))
            MigrateLegacyIfNeeded();

        _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(MaxPendingLines)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
        _writer = new Thread(WriterLoop)
        {
            IsBackground = true,
            Name = "ProximitePC.Journal",
        };
        _writer.Start();
    }

    public static string DefaultDirectory =>
        Path.Combine(SettingsStore.DataDirectory, "journaux");

    public static string LegacyPath =>
        Path.Combine(SettingsStore.DataDirectory, "journal.log");

    public string DirectoryPath => _directory;
    public string FilePath => _currentPath;

    /// <summary>Lignes abandonnées si la file est pleine (ne devrait pas arriver avec Wait).</summary>
    public long DroppedLines => Interlocked.Read(ref _dropped);

    public LogLevel MinimumLevel
    {
        get { lock (_metaLock) return _minLevel; }
        set { lock (_metaLock) _minLevel = value; }
    }

    public event Action<string>? LineWritten;

    public void Write(string message) => Write(LogLevel.Info, message);

    public void Write(LogLevel level, string message) =>
        Write(level, category: null, message);

    public void Write(LogLevel level, LogCategory category, string message) =>
        Write(level, (LogCategory?)category, message);

    public void Info(string message) => Write(LogLevel.Info, message);
    public void Info(LogCategory category, string message) => Write(LogLevel.Info, category, message);
    public void Detailed(string message) => Write(LogLevel.Detailed, message);
    public void Detailed(LogCategory category, string message) => Write(LogLevel.Detailed, category, message);
    public void Debug(string message) => Write(LogLevel.Detailed, message);
    public void Debug(LogCategory category, string message) => Write(LogLevel.Detailed, category, message);

    public void Exception(string context, Exception ex) =>
        Write(LogLevel.Info, LogCategory.Err,
            $"{context} : {ex.GetType().FullName}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");

    private void Write(LogLevel level, LogCategory? category, string message)
    {
        if (_disposed) return;
        if ((int)level > (int)MinimumLevel) return;
        if (LooksLikeSecret(message))
            message = "[message omis : contenu suspecté secret]";
        string cat = category is null ? "" : $"[{CategoryName(category.Value)}] ";
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  [{LevelName(level)}]  {cat}{message}";
        if (!_queue.Writer.TryWrite(line))
        {
            // File saturée : bloquer brièvement plutôt que perdre (exigence « pas de perte »).
            try
            {
                if (_queue.Writer.WaitToWriteAsync().AsTask().Wait(TimeSpan.FromSeconds(2)))
                    _queue.Writer.TryWrite(line);
                else
                    Interlocked.Increment(ref _dropped);
            }
            catch
            {
                Interlocked.Increment(ref _dropped);
            }
        }
        try { LineWritten?.Invoke(line); }
        catch { /* UI ne doit pas casser le journal */ }
    }

    /// <summary>Exporte les fichiers .log du dossier vers un CSV (horodatage;niveau;categorie;message).</summary>
    public string ExportCsv(string? destPath = null)
    {
        Flush(TimeSpan.FromSeconds(2));
        destPath ??= Path.Combine(_directory,
            $"export-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        var sb = new StringBuilder();
        sb.AppendLine("horodatage;niveau;categorie;message");
        lock (_metaLock)
        {
            foreach (var file in EnumerateLogFilesNewestFirst())
            {
                string[] lines;
                try { lines = File.ReadAllLines(file, Encoding.UTF8); }
                catch { continue; }
                foreach (var raw in lines)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    if (TryParseLine(raw, out var ts, out var lvl, out var cat, out var msg))
                        sb.Append(EscapeCsv(ts)).Append(';')
                          .Append(EscapeCsv(lvl)).Append(';')
                          .Append(EscapeCsv(cat)).Append(';')
                          .Append(EscapeCsv(msg)).AppendLine();
                    else
                        sb.Append(";;;").Append(EscapeCsv(raw)).AppendLine();
                }
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destPath))!);
        File.WriteAllText(destPath, sb.ToString(), Encoding.UTF8);
        return destPath;
    }

    /// <summary>
    /// Export time-series aligné sur le graphe :
    /// t_mono;rssi_brut;outlier;rssi_filtre_haut;rssi_filtre_bas;decision.
    /// </summary>
    public static string ExportGraphCsv(
        string destPath,
        double now,
        RssiPoint[] raw,
        EstimatePoint[] history,
        Decision decision)
    {
        var sb = new StringBuilder();
        sb.AppendLine("t_mono;rssi_brut;outlier;rssi_filtre_haut;rssi_filtre_bas;decision;t_wall");
        string wall = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        string dec = decision.ToString();
        int hi = 0;
        foreach (var p in raw.OrderBy(p => p.T))
        {
            while (hi < history.Length - 1 && history[hi + 1].T <= p.T) hi++;
            string haut = "", bas = "";
            if (history.Length > 0 && history[hi].T <= p.T + 0.001)
            {
                haut = history[hi].Haut.ToString("0.00", CultureInfo.InvariantCulture);
                bas = history[hi].Bas.ToString("0.00", CultureInfo.InvariantCulture);
            }
            sb.Append(p.T.ToString("0.000", CultureInfo.InvariantCulture)).Append(';')
              .Append(p.Rssi.ToString("0.00", CultureInfo.InvariantCulture)).Append(';')
              .Append(p.Outlier ? "1" : "0").Append(';')
              .Append(haut).Append(';')
              .Append(bas).Append(';')
              .Append(dec).Append(';')
              .Append(wall).AppendLine();
        }
        // Points d'historique sans brut correspondant (fin de fenêtre)
        foreach (var h in history.OrderBy(h => h.T))
        {
            bool hasRaw = raw.Any(r => Math.Abs(r.T - h.T) < 0.05);
            if (hasRaw) continue;
            sb.Append(h.T.ToString("0.000", CultureInfo.InvariantCulture)).Append(';')
              .Append(';')
              .Append(';')
              .Append(h.Haut.ToString("0.00", CultureInfo.InvariantCulture)).Append(';')
              .Append(h.Bas.ToString("0.00", CultureInfo.InvariantCulture)).Append(';')
              .Append(dec).Append(';')
              .Append(wall).AppendLine();
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destPath))!);
        File.WriteAllText(destPath, sb.ToString(), Encoding.UTF8);
        return destPath;
    }

    public IEnumerable<string> EnumerateLogFilesNewestFirst()
    {
        if (!Directory.Exists(_directory)) yield break;
        foreach (var f in Directory.EnumerateFiles(_directory, FilePrefix + "*.log")
                     .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase))
            yield return f;
    }

    /// <summary>
    /// Attend que toutes les lignes déjà en file soient écrites sur disque
    /// (sentinelle FIFO + signal — déterministe, sans sleep fragile).
    /// </summary>
    public void Flush(TimeSpan? timeout = null)
    {
        if (_disposed) return;
        var wait = timeout ?? TimeSpan.FromSeconds(5);
        using var signal = new ManualResetEventSlim(false);
        _flushWaiters.Enqueue(signal);
        if (!_queue.Writer.TryWrite(FlushSentinel))
        {
            try
            {
                if (_queue.Writer.WaitToWriteAsync().AsTask().Wait(wait))
                    _queue.Writer.TryWrite(FlushSentinel);
            }
            catch
            {
                // file fermée / dispose concurrent
            }
        }
        if (!signal.Wait(wait))
            throw new TimeoutException("Journal.Flush : file non vidée dans le délai imparti.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.Writer.TryComplete();
        if (!_writer.Join(TimeSpan.FromSeconds(3)))
        {
            // best-effort : thread arrière-plan
        }
        while (_flushWaiters.TryDequeue(out var w))
        {
            try { w.Set(); } catch { /* dispose */ }
        }
    }

    private void WriterLoop()
    {
        try
        {
            while (_queue.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
            {
                while (_queue.Reader.TryRead(out var line))
                {
                    if (line == FlushSentinel)
                    {
                        // Une sentinelle = un waiter (FIFO : lignes précédentes déjà écrites).
                        if (_flushWaiters.TryDequeue(out var w))
                        {
                            try { w.Set(); } catch { /* dispose concurrent */ }
                        }
                        continue;
                    }
                    AppendUnlocked(line);
                }
            }
        }
        catch
        {
            // thread journal : ne jamais remonter
        }
        finally
        {
            while (_flushWaiters.TryDequeue(out var w))
            {
                try { w.Set(); } catch { /* dispose */ }
            }
        }
    }

    private void AppendUnlocked(string line)
    {
        lock (_metaLock)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                RotateIfNeededUnlocked();
                File.AppendAllText(_currentPath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // le journal ne doit jamais faire planter l'application
            }
        }
    }

    private void RotateIfNeededUnlocked()
    {
        if (!File.Exists(_currentPath)) return;
        long len;
        try { len = new FileInfo(_currentPath).Length; }
        catch { return; }
        if (len < MaxFileBytes) return;

        string pathN(int n) => Path.Combine(_directory, n == 0 ? FilePrefix + ".log" : $"{FilePrefix}.{n}.log");
        try
        {
            var oldest = pathN(MaxFiles);
            if (File.Exists(oldest)) File.Delete(oldest);
            for (int i = MaxFiles - 1; i >= 1; i--)
            {
                var src = pathN(i);
                if (File.Exists(src)) File.Move(src, pathN(i + 1), overwrite: true);
            }
            File.Move(pathN(0), pathN(1), overwrite: true);
        }
        catch
        {
            // rotation best-effort
        }
        _currentPath = pathN(0);
    }

    private void MigrateLegacyIfNeeded()
    {
        try
        {
            if (!File.Exists(LegacyPath)) return;
            if (File.Exists(_currentPath) && new FileInfo(_currentPath).Length > 0) return;
            Directory.CreateDirectory(_directory);
            File.Copy(LegacyPath, _currentPath, overwrite: false);
        }
        catch { /* optionnel */ }
    }

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Info => "info",
        _ => "detaille",
    };

    private static string CategoryName(LogCategory c) => c switch
    {
        LogCategory.Ble => "ble",
        LogCategory.Filtre => "filtre",
        LogCategory.Fsm => "fsm",
        LogCategory.Ui => "ui",
        LogCategory.Sys => "sys",
        LogCategory.Err => "err",
        LogCategory.Graph => "graph",
        _ => "sys",
    };

    internal static bool TryParseLine(string raw, out string ts, out string level, out string category, out string message)
    {
        ts = ""; level = ""; category = ""; message = raw;
        int bracket = raw.IndexOf('[');
        int bracketEnd = raw.IndexOf(']');
        if (bracket > 0 && bracketEnd > bracket)
        {
            ts = raw[..bracket].Trim();
            level = raw[(bracket + 1)..bracketEnd].Trim();
            message = raw[(bracketEnd + 1)..].TrimStart(' ', '\t');
            // Catégorie optionnelle « [ble] msg »
            if (message.Length > 2 && message[0] == '[')
            {
                int cEnd = message.IndexOf(']');
                if (cEnd > 1)
                {
                    category = message[1..cEnd];
                    message = message[(cEnd + 1)..].TrimStart(' ', '\t');
                }
            }
            return true;
        }
        if (raw.Length >= 19 && raw[4] == '-' && raw[10] == ' ')
        {
            ts = raw[..19];
            level = "info";
            message = raw[19..].TrimStart();
            return true;
        }
        return false;
    }

    /// <summary>Ancienne signature (3 champs) pour compat tests internes.</summary>
    internal static bool TryParseLine(string raw, out string ts, out string level, out string message)
    {
        bool ok = TryParseLine(raw, out ts, out level, out _, out message);
        return ok;
    }

    private static string EscapeCsv(string s)
    {
        if (s.Contains('"') || s.Contains(';') || s.Contains('\n') || s.Contains('\r'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    /// <summary>Refuse d'écrire si le message semble contenir un secret (défense en profondeur).</summary>
    public static bool LooksLikeSecret(string message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        // HMAC tronqué = 20 hex ; clé = 64 hex ; QR PXK1: — keyId public = 8 hex (autorisé)
        if (message.Contains("PXK1:", StringComparison.OrdinalIgnoreCase)) return true;
        int hexRun = 0;
        foreach (char c in message)
        {
            bool hex = (c is >= '0' and <= '9') || (c is >= 'a' and <= 'f') || (c is >= 'A' and <= 'F');
            if (hex) { hexRun++; if (hexRun >= 20) return true; }
            else hexRun = 0;
        }
        return false;
    }
}
