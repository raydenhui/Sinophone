using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativeRawDataStoreTests
{
    [Theory]
    [InlineData("", "2026.11.03", true)]
    [InlineData("2026.11.03", "2026.11.03", false)]
    [InlineData("2026.11.03.0000.0000", "2026.11.03", false)]
    [InlineData("2026.11.01", "2026.11.03", true)]
    [InlineData("2026.10.30", "2026.11.03", true)]
    [InlineData("2026.11.05", "2026.11.03", false)]
    [InlineData("2026.12.01", "2026.11.03", false)]
    [InlineData("2026.11.03", "", false)]
    public void NeedsAutomaticUpdateComparesTheInstalledSourceWithTheGame(
        string installed,
        string target,
        bool expected)
        => Assert.Equal(expected, NativeRawDataStore.NeedsAutomaticUpdate(installed, target));

    [Fact]
    public void ANewerSourceIsNotDownloadedAgain()
    {
        // TC ships a source newer than the running global client. Downloading it again would
        // repeat a large download on every start and would not make the versions equal.
        Assert.False(NativeRawDataStore.NeedsAutomaticUpdate("2026.11.05", "2026.11.03"));
    }

    [Theory]
    [InlineData("2026.11.05", "2026.11.03", true)]
    [InlineData("2026.11.03", "2026.11.05", false)]
    [InlineData("2026.11.05", "2026.11.05", false)]
    public void IsNewerUsesNumericVersionParts(string source, string target, bool expected)
        => Assert.Equal(expected, NativeRawDataStore.IsNewer(source, target));
}
