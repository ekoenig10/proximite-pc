namespace ProximitePC.Services;

/// <summary>Buffer du journal affiché dans le panneau UI (filtre catégorie, limite de lignes).</summary>
public sealed class JournalUiService
{
    public const int MaxUiLogLines = 2000;

    private readonly List<string> _logLines = new();
    private string _categoryFilter = "";

    public string CategoryFilter
    {
        get => _categoryFilter;
        set => _categoryFilter = value ?? "";
    }

    public void Append(string line)
    {
        _logLines.Add(line);
        while (_logLines.Count > MaxUiLogLines) _logLines.RemoveAt(0);
    }

    public string BuildDisplayText()
    {
        IEnumerable<string> lines = _logLines;
        if (!string.IsNullOrEmpty(_categoryFilter))
            lines = _logLines.Where(l => l.Contains($"[{_categoryFilter}]", StringComparison.OrdinalIgnoreCase));
        return string.Join(Environment.NewLine, lines);
    }
}