using Sinophone.Fonts;

namespace Sinophone.Tests;

/// <summary>
/// Required font file list, atlas texture limits, lobby aliasing, and path validation.
/// </summary>
public class FontPackFilesTests
{
    [Fact]
    public void Required_HasTheWholeInGameFontSet()
    {
        Assert.Equal(25, FontPackFiles.Required.Count);
        Assert.Equal(
            FontPackFiles.Required.Count,
            FontPackFiles.Required.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(FontPackFiles.Required, static path => Assert.StartsWith("common/font/", path));
        Assert.Contains("common/font/axis_12.fdt", FontPackFiles.Required);
        Assert.Contains("common/font/font1.tex", FontPackFiles.Required);
        Assert.Contains("common/font/font2.tex", FontPackFiles.Required);
    }

    [Fact]
    public void Normalize_LowercasesAndUsesForwardSlashes()
        => Assert.Equal("common/font/axis_12.fdt", FontPackFiles.Normalize(@"\Common\Font\AXIS_12.fdt "));

    [Fact]
    public void IsRequired_IgnoresCaseAndSeparators()
        => Assert.True(FontPackFiles.IsRequired(@"COMMON\FONT\Font1.TEX"));

    [Fact]
    public void IsRequired_IsFalseForAnotherFile()
        => Assert.False(FontPackFiles.IsRequired("common/font/font_lobby1.tex"));

    [Theory]
    [InlineData("common/font/font3.tex", true)]
    [InlineData("common/font/font7.tex", true)]
    [InlineData("common/font/font8.tex", false)]
    [InlineData("common/font/font14.tex", false)]
    [InlineData("common/font/font_lobby3.tex", true)]
    [InlineData("common/font/font_lobby6.tex", true)]
    [InlineData("common/font/font_lobby7.tex", false)]
    [InlineData("common/font/font_lobby8.tex", false)]
    [InlineData("common/font/axis_12_lobby.fdt", true)]
    [InlineData("common/font/font.tex", false)]
    [InlineData("common/font/font_chn_1.tex", false)]
    [InlineData("common/font/unrelated.tex", false)]
    public void IsSupported_AcceptsExtraAtlasAndLobbyFilesOnly(string path, bool expected)
        => Assert.Equal(expected, FontPackFiles.IsSupported(path));

    [Fact]
    public void ExceedsAtlasLimit_FlagsInGameAboveSevenAndLobbyAboveSix()
    {
        Assert.False(FontPackFiles.ExceedsAtlasLimit(["common/font/font1.tex", "common/font/font7.tex"], out var okMax));
        Assert.Equal(7, okMax);

        Assert.True(FontPackFiles.ExceedsAtlasLimit(["common/font/font1.tex", "common/font/font8.tex"], out var badMax, out var inGameLimit, out var inGameIsLobby));
        Assert.Equal(8, badMax);
        Assert.Equal(FontPackFiles.MaxAtlasTextures, inGameLimit);
        Assert.False(inGameIsLobby);

        Assert.False(FontPackFiles.ExceedsAtlasLimit(["common/font/font_lobby1.tex", "common/font/font_lobby6.tex"], out var okLobby));
        Assert.Equal(6, okLobby);

        Assert.True(FontPackFiles.ExceedsAtlasLimit(["common/font/font_lobby1.tex", "common/font/font_lobby7.tex"], out var badLobby, out var lobbyLimit, out var isLobby));
        Assert.Equal(7, badLobby);
        Assert.Equal(FontPackFiles.MaxLobbyAtlasTextures, lobbyLimit);
        Assert.True(isLobby);
    }

    [Fact]
    public void WithLobbyFallback_MirrorsInGamePackWhenItFitsWithinSixTextures()
    {
        var localPaths = FontPackFiles.Required
            .Concat(["common/font/font3.tex", "common/font/font6.tex"])
            .ToDictionary(
                static gamePath => gamePath,
                static gamePath => Path.Combine(@"C:\fonts", FontPackFiles.NameOf(gamePath)),
                StringComparer.OrdinalIgnoreCase);

        var merged = FontPackFiles.WithLobbyFallback(localPaths, out var aliased);

        Assert.True(aliased);
        Assert.Equal(localPaths.Count * 2, merged.Count);
        Assert.Equal(localPaths["common/font/axis_12.fdt"], merged["common/font/axis_12_lobby.fdt"]);
        Assert.Equal(localPaths["common/font/miedingermid_18.fdt"], merged["common/font/miedingermid_18_lobby.fdt"]);
        Assert.Equal(localPaths["common/font/font1.tex"], merged["common/font/font_lobby1.tex"]);
        Assert.Equal(localPaths["common/font/font6.tex"], merged["common/font/font_lobby6.tex"]);
    }

    [Fact]
    public void WithLobbyFallback_SkipsAliasingWhenInGamePackUsesSevenTextures()
    {
        var localPaths = FontPackFiles.Required
            .Concat(["common/font/font7.tex"])
            .ToDictionary(
                static gamePath => gamePath,
                static gamePath => Path.Combine(@"C:\fonts", FontPackFiles.NameOf(gamePath)),
                StringComparer.OrdinalIgnoreCase);

        var merged = FontPackFiles.WithLobbyFallback(localPaths, out var aliased);

        Assert.False(aliased);
        Assert.Same(localPaths, merged);
        Assert.False(merged.ContainsKey("common/font/axis_12_lobby.fdt"));
    }

    [Fact]
    public void WithLobbyFallback_LeavesExplicitLobbyPackUntouched()
    {
        var localPaths = FontPackFiles.Required
            .Concat(["common/font/font_lobby1.tex", "common/font/axis_12_lobby.fdt"])
            .ToDictionary(
                static gamePath => gamePath,
                static gamePath => Path.Combine(@"C:\fonts", FontPackFiles.NameOf(gamePath)),
                StringComparer.OrdinalIgnoreCase);

        var merged = FontPackFiles.WithLobbyFallback(localPaths, out var aliased);

        Assert.False(aliased);
        Assert.Same(localPaths, merged);
        Assert.False(merged.ContainsKey("common/font/miedingermid_18_lobby.fdt"));
    }

    [Fact]
    public void NameOf_ReturnsTheFileName()
        => Assert.Equal("axis_12.fdt", FontPackFiles.NameOf("common/font/axis_12.fdt"));

    [Fact]
    public void FitsDescriptor_StopsAtTheGameBuffer()
    {
        Assert.True(FontPackFiles.FitsDescriptor(new string('a', 259)));
        Assert.False(FontPackFiles.FitsDescriptor(new string('a', 260)));
    }

    [Theory]
    [InlineData("common/font/sub/axis_12_lobby.fdt")]
    [InlineData(@"common\font\nested\font1.tex")]
    [InlineData("common/font/a/b/font_lobby1.tex")]
    public void IsSupported_RejectsNestedSubdirectories(string path)
        => Assert.False(FontPackFiles.IsSupported(path));
}
