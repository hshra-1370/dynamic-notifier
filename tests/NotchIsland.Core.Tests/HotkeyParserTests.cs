using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.Core.Tests;

public sealed class HotkeyParserTests
{
    [Fact]
    public void Defaults_AllSixActions_ParseSuccessfully()
    {
        var defaults = HotkeyDefaults.CreateDefaultMap();
        Assert.Equal(6, defaults.Count);

        foreach (var (action, shortcut) in defaults)
        {
            var ok = HotkeyParser.TryParse(action, shortcut, out var binding, out var error);
            Assert.True(ok, $"Failed to parse {action}: {error}");
            Assert.NotNull(binding);
            Assert.Equal(shortcut, binding!.DisplayText);
            Assert.True(binding.Modifiers.HasFlag(HotkeyModifiers.NoRepeat));
        }
    }

    [Theory]
    [InlineData("control + alt + n", "Ctrl+Alt+N", (uint)'N')]
    [InlineData("Alt+Shift+F9", "Alt+Shift+F9", 0x78u)]
    [InlineData("Win+Ctrl+Space", "Ctrl+Win+Space", 0x20u)]
    public void TryParse_ValidCombos_NormalizesDisplayText(string raw, string expectedDisplay, uint expectedVk)
    {
        var ok = HotkeyParser.TryParse(HotkeyAction.ToggleIsland, raw, out var binding, out var error);
        Assert.True(ok, error);
        Assert.NotNull(binding);
        Assert.Equal(expectedDisplay, binding!.DisplayText);
        Assert.Equal(expectedVk, binding.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+Alt")]
    [InlineData("N")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+UnknownKey")]
    public void TryParse_InvalidCombos_ReturnsFalse(string raw)
    {
        var ok = HotkeyParser.TryParse(HotkeyAction.ToggleIsland, raw, out var binding, out var error);
        Assert.False(ok);
        Assert.Null(binding);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
