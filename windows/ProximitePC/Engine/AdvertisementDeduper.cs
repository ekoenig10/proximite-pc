namespace ProximitePC.Engine;

/// <summary>
/// Resultat du dedoublonnage d'une annonce PXK1 deja authentifiee.
/// </summary>
public enum DedupOutcome
{
    /// <summary>Nouvelle mesure a injecter dans les filtres et le taux.</summary>
    Unique,
    /// <summary>
    /// Doublon physique (ex. advertising + scan response) : signal vu, mais pas recompte
    /// dans le taux ni dans Hampel/p75/pente.
    /// </summary>
    DuplicateIgnored,
}

/// <summary>
/// Dedoublonne les annonces authentifiees qui partagent le meme (keyId, compteur)
/// a moins de <see cref="GapMs"/> ms. Les emissions legitimes (~100 ms) restent distinctes ;
/// le compteur PXK1 ne change que toutes les 30 s, donc un dedoublonnage « une fois par
/// compteur » supprimerait presque toute la serie RSSI.
/// Thread-safe.
/// </summary>
public sealed class AdvertisementDeduper
{
    /// <summary>Ecart maximal (ms) pour considerer deux annonces comme le meme evenement radio.</summary>
    public const double GapMs = 40.0;

    /// <summary>Retention de l'etat (s) pour ne pas garder des entrees indefiniment.</summary>
    public const double RetentionSec = 2.0;

    private readonly object _lock = new();
    private readonly Dictionary<ulong, double> _lastAcceptedT = new();

    public long TotalSeen { get; private set; }
    public long TotalUnique { get; private set; }
    public long TotalDuplicates { get; private set; }

    /// <summary>Cle composite : 4 octets keyId + compteur (32 bits) → 64 bits.</summary>
    public static ulong MakeKey(ReadOnlySpan<byte> keyId4, uint counter)
    {
        if (keyId4.Length < 4) throw new ArgumentException("keyId de 4 octets attendu.", nameof(keyId4));
        ulong id = ((ulong)keyId4[0] << 24) | ((ulong)keyId4[1] << 16) | ((ulong)keyId4[2] << 8) | keyId4[3];
        return (id << 32) | counter;
    }

    public static bool TryReadIdentity(ReadOnlySpan<byte> payload, out ReadOnlySpan<byte> keyId, out uint counter)
    {
        keyId = default;
        counter = 0;
        if (payload.Length < 9) return false;
        keyId = payload.Slice(1, 4);
        counter = ((uint)payload[5] << 24) | ((uint)payload[6] << 16) | ((uint)payload[7] << 8) | payload[8];
        return true;
    }

    /// <summary>
    /// Decide si l'annonce authentifiee est unique pour les filtres.
    /// Toujours appeler apres authentification : un doublon n'est PAS un rejeu hostile.
    /// </summary>
    public DedupOutcome Consider(ReadOnlySpan<byte> keyId4, uint counter, double tMono)
    {
        ulong key = MakeKey(keyId4, counter);
        lock (_lock)
        {
            TotalSeen++;
            PruneLocked(tMono);
            if (_lastAcceptedT.TryGetValue(key, out double prev) && (tMono - prev) * 1000.0 < GapMs)
            {
                TotalDuplicates++;
                return DedupOutcome.DuplicateIgnored;
            }
            _lastAcceptedT[key] = tMono;
            TotalUnique++;
            return DedupOutcome.Unique;
        }
    }

    public DedupOutcome ConsiderPayload(ReadOnlySpan<byte> payload, double tMono)
    {
        if (!TryReadIdentity(payload, out var keyId, out uint counter))
            return DedupOutcome.Unique; // format inattendu : ne pas bloquer
        return Consider(keyId, counter, tMono);
    }

    public void Reset()
    {
        lock (_lock)
        {
            _lastAcceptedT.Clear();
            TotalSeen = 0;
            TotalUnique = 0;
            TotalDuplicates = 0;
        }
    }

    private void PruneLocked(double now)
    {
        if (_lastAcceptedT.Count == 0) return;
        var stale = new List<ulong>();
        foreach (var kv in _lastAcceptedT)
            if (now - kv.Value > RetentionSec) stale.Add(kv.Key);
        foreach (var k in stale) _lastAcceptedT.Remove(k);
    }
}
