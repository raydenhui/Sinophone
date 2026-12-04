using Sinophone.Display;

namespace Sinophone.Tests;

internal static class TestConfiguration
{
    /// <summary>Applies the v5 surface mapping for tests that still build a legacy config.</summary>
    public static Configuration Legacy(Configuration configuration)
    {
        ConfigurationMigration.SyncLegacySurfaceSettings(configuration);
        return configuration;
    }
}
