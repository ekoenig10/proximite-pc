using System.Globalization;
using System.IO;
using System.Text;

namespace ProximitePC.Engine;

public enum LogLevel
{
    Info = 0,
    Debug = 1,
}

/// <summary>
/// Journal rotatif dans %APPDATA%\ble-proximite\journaux\.
/// Niveaux info/debug ; rotation 5 × 2 Mo ; export CSV.
/// Ne contient jamais la clé d'appairage ni le HMAC complet.
/// </summary>
public sealed class Journal
{
    public const long MaxFileBytes = 2_000_000;
    public const int MaxFiles = 5;
    public const string FilePrefix = "proximite";

    private readonly object _lock = new();
    private readonly string _directory;
    private string _currentPath;
    private LogLevel _minLevel = LogLevel.Info;

    public Journal(string? directory = null)
    {
        _directory = directory ?? DefaultDirectory;
        Directory.CreateDirectory(_directory);
        _currentPath = Path.Combine(_directory, FilePrefix + ".log");
        // Ne migrer l'ancien journal.log que pour le dossier utilisateur réel (pas les tests).
        if (directory is null ||
            string.Equals(Path.GetFullPath(_directory), Path.GetFullPath(DefaultDirectory), StringComparison.OrdinalIgnoreCase))
            MigrateLegacyIfNeeded();
    }

    public static string DefaultDirectory =>
        Path.Combine(SettingsStore.DataDirectory, "journaux");

    /// <summary>Ancien fichier unique (avant 1.2) — conserve en lecture seule.</summary>
    public static string LegacyPath =>
        Path.Combine(SettingsStore.DataDirectory, "journal.log");

    public string DirectoryPath => _directory;
    public string FilePath => _currentPath;

    public LogLevel MinimumLevel
    {
        get { lock (_lock) return _minLevel; }
        set { lock (_lock) _minLevel = value; }
    }

    public event Action<string>? LineWritten;

    public void Write(string message) => Write(LogLevel.Info, message);

    public void Write(LogLevel level, string message)
    {
        if (level > MinimumLevel) return;
        if (LooksLikeSecret(message))
            message = "[message omis : contenu suspecté secret]";
        // Horodatage à la milliseconde ; niveau en clair.
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  [{LevelName(level)}]  {message}";
        lock (_lock)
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
        LineWritten?.Invoke(line);
    }

    public void Info(string message) => Write(LogLevel.Info, message);
    public void Debug(string message) => Write(LogLevel.Debug, message);

    /// <summary>Exporte les fichiers .log du dossier vers un CSV (horodatage;niveau;message).</summary>
    public string ExportCsv(string? destPath = null)
    {
        destPath ??= Path.Combine(_directory,
            $"export-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        var sb = new StringBuilder();
        sb.AppendLine("horodatage;niveau;message");
        lock (_lock)
        {
            foreach (var file in EnumerateLogFilesNewestFirst())
            {
                string[] lines;
                try { lines = File.ReadAllLines(file, Encoding.UTF8); }
                catch { continue; }
                foreach (var raw in lines)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    if (TryParseLine(raw, out var ts, out var lvl, out var msg))
                        sb.Append(EscapeCsv(ts)).Append(';')
                          .Append(EscapeCsv(lvl)).Append(';')
                          .Append(EscapeCsv(msg)).AppendLine();
                    else
                        sb.Append(";;").Append(EscapeCsv(raw)).AppendLine();
                }
            }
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

    private void RotateIfNeededUnlocked()
    {
        if (!File.Exists(_currentPath)) return;
        long len;
        try { len = new FileInfo(_currentPath).Length; }
        catch { return; }
        if (len < MaxFileBytes) return;

        // proximite.log → proximite.1.log … proximite.4.log ; supprimer .5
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
        LogLevel.Debug => "debug",
        _ => "info",
    };

    internal static bool TryParseLine(string raw, out string ts, out string level, out string message)
    {
        ts = ""; level = ""; message = raw;
        // "yyyy-MM-dd HH:mm:ss.fff  [info]  msg" ou ancien "yyyy-MM-dd HH:mm:ss  msg"
        int bracket = raw.IndexOf('[');
        int bracketEnd = raw.IndexOf(']');
        if (bracket > 0 && bracketEnd > bracket)
        {
            ts = raw[..bracket].Trim();
            level = raw[(bracket + 1)..bracketEnd].Trim();
            message = raw[(bracketEnd + 1)..].TrimStart(' ', '\t');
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
