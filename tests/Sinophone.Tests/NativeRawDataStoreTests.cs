using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativeRawDataStoreTests
{
    [Theory]
    [InlineData("2026.11.05", "2026.11.03", true)]
    [InlineData("2026.11.03", "2026.11.05", false)]
    [InlineData("2026.11.05", "2026.11.05", false)]
    public void IsNewerUsesNumericVersionParts(string source, string target, bool expected)
        => Assert.Equal(expected, NativeRawDataStore.IsNewer(source, target));
}
