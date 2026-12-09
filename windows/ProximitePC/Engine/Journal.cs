using System.IO;
using System.Text;

namespace ProximitePC.Engine;

/// <summary>Journal local %APPDATA%\ble-proximite\journal.log. Ne contient jamais de cle ni de secret.</summary>
public sealed class Journal
{
    private const long MaxBytes = 1_000_000;
    private readonly object _lock = new();
    private readonly string _path;

    public Journal(string? path = null)
    {
        _path = path ?? DefaultPath;
    }

    public static string DefaultPath => Path.Combine(SettingsStore.DataDirectory, "journal.log");

    public string FilePath => _path;

    public event Action<string>? LineWritten;

    public void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}";
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes)
                    File.Move(_path, _path + ".1", overwrite: true);
                File.AppendAllText(_path, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // le journal ne doit jamais faire planter l'application
            }
        }
        LineWritten?.Invoke(line);
    }
}
