using System.Globalization;
using System.Security.Cryptography;

namespace ProximitePC.Engine;

/// <summary>
/// Identifiant Bluetooth pseudonymisé : sel aléatoire par exécution + HMAC tronqué.
/// Jamais l'adresse MAC réelle dans le journal.
/// </summary>
public sealed class DeviceAnon
{
    private readonly byte[] _salt;

    public DeviceAnon()
    {
        _salt = new byte[16];
        RandomNumberGenerator.Fill(_salt);
    }

    /// <summary>Retourne un id court (8 hex) stable pour cette exécution.</summary>
    public string Hash(ulong bluetoothAddress)
    {
        Span<byte> addr = stackalloc byte[8];
        BitConverter.TryWriteBytes(addr, bluetoothAddress);
        Span<byte> mac = stackalloc byte[32];
        HMACSHA256.HashData(_salt, addr, mac);
        // 4 octets = 8 hex (< 20 pour LooksLikeSecret)
        return Convert.ToHexString(mac[..4]).ToLowerInvariant();
    }

    /// <summary>True si le texte contient l'adresse Bluetooth brute (ulong décimal).</summary>
    public static bool LooksLikeRawAddress(string text, ulong address) =>
        text.Contains(address.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
