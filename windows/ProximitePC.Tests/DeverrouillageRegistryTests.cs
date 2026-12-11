using Microsoft.Win32;
using ProximitePC.Services.Deverrouillage;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>
/// Bug 1.6.2 : OpenSubKey(writable) exige CreateSubKey ; l'ACL Setup n'accorde que SetValue+ReadKey.
/// </summary>
public class DeverrouillageRegistryTests
{
    private sealed class FakeReg : IRegistryProbe
    {
        public HashSet<string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Dictionary<string, object>> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> DenyCreate { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> DenySetValue { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> OpenModes { get; } = new();

        private static string Id(RegistryHive hive, string sub) => hive + "\\" + sub;

        public bool KeyExists(RegistryHive hive, string subKey) => Keys.Contains(Id(hive, subKey));

        public bool TryGetDword(RegistryHive hive, string subKey, string name, out int value)
        {
            value = 0;
            if (!Values.TryGetValue(Id(hive, subKey), out var map)) return false;
            if (!map.TryGetValue(name, out var raw)) return false;
            value = Convert.ToInt32(raw);
            return true;
        }

        public bool TryGetString(RegistryHive hive, string subKey, string name, out string? value)
        {
            value = null;
            return false;
        }

        public RegistryWriteResult TryWriteValues(
            RegistryHive hive,
            string subKey,
            IReadOnlyList<RegistryValueWrite> values,
            bool createIfMissing)
        {
            var id = Id(hive, subKey);
            OpenModes.Add(createIfMissing ? "create" : "setvalue-only");
            if (!Keys.Contains(id))
            {
                if (!createIfMissing)
                    return RegistryWriteResult.KeyMissing();
                if (DenyCreate.Contains(id))
                    return RegistryWriteResult.AccessDenied("registre machine non mis à jour : accès refusé — réinstaller le module");
                Keys.Add(id);
                Values[id] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            }
            if (DenySetValue.Contains(id))
                return RegistryWriteResult.AccessDenied("registre machine non mis à jour : accès refusé — réinstaller le module");
            if (!Values.ContainsKey(id))
                Values[id] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in values)
                Values[id][v.Name] = v.Value;
            return RegistryWriteResult.Success();
        }
    }

    [Fact]
    public void Ecriture_HKLM_utilise_droits_minimaux_SetValue_sans_CreateSubKey()
    {
        var reg = new FakeReg();
        reg.Keys.Add(RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey);
        reg.Values[RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey] =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["Actif"] = 0,
                ["BesoinResaisie"] = 1,
            };
        // Refuse CreateSubKey (comme ACL utilisateur) mais accepte SetValue.
        reg.DenyCreate.Add(RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey);

        var r = DeverrouillageRegistry.TryWriteIdentity(reg, actif: 1, besoinResaisie: 0, "DOM", "user");
        Assert.True(r.Ok);
        Assert.Contains("setvalue-only", reg.OpenModes);
        Assert.Equal(1, Convert.ToInt32(reg.Values[RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey]["Actif"]));
        Assert.Equal(0, Convert.ToInt32(reg.Values[RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey]["BesoinResaisie"]));
    }

    [Fact]
    public void Echec_ecriture_HKLM_existant_remonte_message_clair_sans_secret()
    {
        var reg = new FakeReg();
        reg.Keys.Add(RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey);
        reg.DenySetValue.Add(RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey);

        var r = DeverrouillageRegistry.TryWriteIdentity(reg, 1, 0, "DOM", "user");
        Assert.False(r.Ok);
        Assert.Equal(RegistryWriteStatus.AccessDenied, r.Status);
        Assert.Contains("accès refusé", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("réinstaller", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mot de passe", r.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sans_HKLM_ecriture_HKCU_seule_suffit()
    {
        var reg = new FakeReg();
        var r = DeverrouillageRegistry.TryWriteIdentity(reg, 1, 0, "DOM", "user");
        Assert.True(r.Ok);
        Assert.True(reg.KeyExists(RegistryHive.CurrentUser, DeverrouillageRegistry.SubKey));
        Assert.False(reg.KeyExists(RegistryHive.LocalMachine, DeverrouillageRegistry.SubKey));
    }
}
