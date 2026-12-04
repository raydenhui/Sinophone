using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativePageServiceHelpersTests
{
    [Fact]
    public void FormatRealErrors_ReturnsNullWhenAllSkippedEntriesAreExpected()
    {
        var skipped = new[]
        {
            "custom/002/CmnDefMasterpieceSupplyDuty_00262: no EXH",
            "ENpcBase: not in pack",
            "TerritoryType: raw row layout differs",
            "Addon: raw page 0 missing",
            "Talk: carries other rows",
        };

        Assert.Null(NativePageService.FormatRealErrors(skipped));
        Assert.Null(NativePageService.FormatRealErrors([]));
        Assert.Null(NativePageService.FormatRealErrors(null));
    }

    [Fact]
    public void FormatRealErrors_KeepsGenuineErrorsAndCapsAtSix()
    {
        var skipped = new[]
        {
            "custom/002/CmnDefMasterpieceSupplyDuty_00262: no EXH",
            "err1: write failed",
            "err2: live rows kept: bad count",
            "err3: failed",
            "err4: failed",
            "err5: failed",
            "err6: failed",
            "err7: should be truncated",
        };

        var formatted = NativePageService.FormatRealErrors(skipped);

        Assert.NotNull(formatted);
        Assert.Contains("err1: write failed", formatted);
        Assert.Contains("err6: failed", formatted);
        Assert.DoesNotContain("CmnDefMasterpieceSupplyDuty", formatted);
        Assert.DoesNotContain("err7: should be truncated", formatted);
    }

    [Fact]
    public void ExhSchema_HasLanguages_DistinguishesLocalizedFromAgnostic()
    {
        var localizedExh = BuildExh(languages: [1, 2, 3, 4]);
        var agnosticExh = BuildExh(languages: [0]);
        var emptyLanguagesExh = BuildExh(languages: []);

        Assert.True(ExhSchema.Parse(localizedExh).HasLanguages);
        Assert.False(ExhSchema.Parse(agnosticExh).HasLanguages);
        Assert.False(ExhSchema.Parse(emptyLanguagesExh).HasLanguages);
    }

    private static byte[] BuildExh(int[] languages)
    {
        var bytes = new byte[32 + languages.Length * 2];
        bytes[0] = (byte)'E';
        bytes[1] = (byte)'X';
        bytes[2] = (byte)'H';
        bytes[3] = (byte)'F';
        bytes[4] = 0;
        bytes[5] = 3;
        bytes[13] = (byte)languages.Length;
        for (var i = 0; i < languages.Length; i++)
        {
            bytes[32 + i * 2] = (byte)(languages[i] >> 8);
            bytes[32 + i * 2 + 1] = (byte)languages[i];
        }

        return bytes;
    }
}
