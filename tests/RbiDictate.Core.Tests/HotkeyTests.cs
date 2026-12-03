using RbiDictate.Core.Settings;
using static RbiDictate.Core.Settings.HotkeyChord;

namespace RbiDictate.Core.Tests;

public class HotkeyTests
{
    [Fact]
    public void CtrlWinAcceptsEitherSide()
    {
        var chord = HotkeyChord.Parse("ctrl + win");
        Assert.Equal("Ctrl+Win", chord.Text);
        Assert.True(chord.UsesWinKey);
        Assert.True(chord.IsSatisfiedBy(new HashSet<int> { VK_RCONTROL, VK_LWIN }));
        Assert.False(chord.IsSatisfiedBy(new HashSet<int> { VK_LCONTROL }));
        Assert.False(chord.IsTriggerKey(VK_LWIN));
    }

    [Fact]
    public void ModifiersPlusKey()
    {
        var chord = HotkeyChord.Parse("Ctrl+Alt+Space");
        Assert.True(chord.IsTriggerKey(0x20));
        Assert.True(chord.IsSatisfiedBy(new HashSet<int> { VK_LCONTROL, VK_RMENU, 0x20 }));
        Assert.False(chord.UsesWinKey);
    }

    [Theory]
    [InlineData("F9", 0x78)]
    [InlineData("f24", 0x87)]
    [InlineData("RAlt", VK_RMENU)]
    [InlineData("vk7c", 0x7C)]
    [InlineData("D", 0x44)]
    public void SingleKeys(string text, int vk) => Assert.True(HotkeyChord.Parse(text).Contains(vk));

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+Banana")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Ctrl")]
    [InlineData("F25")]
    public void RejectsBadHotkeys(string text) => Assert.Throws<FormatException>(() => HotkeyChord.Parse(text));
}
