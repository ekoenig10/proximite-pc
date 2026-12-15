using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class SoftLockInputGuardTests
{
    [Theory]
    [InlineData(0x0200, false)] // MOUSEMOVE
    [InlineData(0x0201, true)] // LBUTTONDOWN
    [InlineData(0x0202, true)] // LBUTTONUP
    [InlineData(0x0204, true)] // RBUTTONDOWN
    [InlineData(0x020A, true)] // MOUSEWHEEL
    [InlineData(0x020E, true)] // MOUSEHWHEEL
    public void IsBlockingMouseMessage_filtre_clics_pas_le_move(int msg, bool expected)
    {
        Assert.Equal(expected, SoftLockInputGuard.IsBlockingMouseMessage(msg));
    }

    [Fact]
    public void ShouldBlockKey_bloque_win_et_alt_tab_pas_les_lettres()
    {
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x5B))); // LWIN
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x5C))); // RWIN
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x09, alt: true))); // Alt+Tab
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x73, alt: true))); // Alt+F4
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x20, alt: true))); // Alt+Espace
        Assert.False(SoftLockInputGuard.ShouldBlockKey(Key(0x41))); // 'A' pour MDP
        Assert.False(SoftLockInputGuard.ShouldBlockKey(Key(0x4B))); // 'K' seul (urgence = chord)
    }

    [Fact]
    public void IsEmergencyChord_exige_k_et_refuse_sans_modificateurs()
    {
        // Ctrl/Shift physiques via GetAsyncKeyState : non simulables ici.
        // On garantit que K seul / Alt+K sans Ctrl+Shift ne passent pas pour urgence.
        Assert.False(SoftLockInputGuard.IsEmergencyChord(Key(0x4B)));
        Assert.False(SoftLockInputGuard.IsEmergencyChord(Key(0x4B, alt: true)));
        Assert.False(SoftLockInputGuard.IsEmergencyChord(Key(0x41, alt: true))); // autre lettre
    }

    private static SoftLockInputGuard.KbdLlHookStruct Key(int vk, bool alt = false) =>
        new()
        {
            VkCode = vk,
            Flags = alt ? 0x20 : 0,
        };
}
