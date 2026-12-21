namespace Sinophone.Tests;

/// <summary>
/// Resolves repository-relative paths starting from <see cref="AppContext.BaseDirectory"/>,
/// independent of where test source files live.
/// </summary>
internal static class RepoPaths
{
    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Sinophone.sln")))
                return dir.FullName;

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Sinophone.sln above test output directory.");
    }
}
