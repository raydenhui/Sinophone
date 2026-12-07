using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Lock-free, atomically swappable EXD route table read by <see cref="GameFileRedirectHook"/>
/// on the game's file thread.
/// </summary>
internal sealed class GameFileRedirectResolver
{
    private static readonly IReadOnlyDictionary<string, string> EmptyRoutes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyDictionary<string, string> _routes = EmptyRoutes;

    public int Count => Volatile.Read(ref _routes).Count;

    public IReadOnlyDictionary<string, string> Snapshot() => Volatile.Read(ref _routes);

    public void Update(IReadOnlyDictionary<string, string> routes)
    {
        var copy = new Dictionary<string, string>(routes.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (gamePath, localPath) in routes)
            copy[NativePagePool.NormalizeGamePath(gamePath)] = localPath;

        Interlocked.Exchange(ref _routes, copy);
    }

    public void Clear()
        => Interlocked.Exchange(ref _routes, EmptyRoutes);

    public string? Resolve(string gamePath)
    {
        var routes = Volatile.Read(ref _routes);
        if (routes.Count == 0 || string.IsNullOrEmpty(gamePath))
            return null;

        return routes.TryGetValue(NativePagePool.NormalizeGamePath(gamePath), out var local)
            ? local
            : null;
    }
}
