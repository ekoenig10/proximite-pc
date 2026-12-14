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
    public void ShouldBlockKey_bloque_win_et_alt_tab()
    {
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x5B))); // LWIN
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x5C))); // RWIN
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x09, alt: true))); // Alt+Tab
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x73, alt: true))); // Alt+F4
        Assert.True(SoftLockInputGuard.ShouldBlockKey(Key(0x20, alt: true))); // Alt+Espace
        Assert.False(SoftLockInputGuard.ShouldBlockKey(Key(0x41))); // 'A' pour MDP
    }

    private static SoftLockInputGuard.KbdLlHookStruct Key(int vk, bool alt = false) =>
        new()
        {
            VkCode = vk,
            Flags = alt ? 0x20 : 0,
        };
}
