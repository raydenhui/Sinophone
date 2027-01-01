using System.Diagnostics;
using System.Text;

namespace Sinophone.Data;

/// <summary>
/// Reads and writes the finished index, so a later start does not have to parse the
/// artifact and read every live sheet row again.
/// </summary>
/// <remarks>
/// Only the lookup tables are stored. The sheet descriptors hold Lumina objects and
/// are rebuilt on the game thread. A cache is used only when its key matches the
/// current inputs; otherwise the store is rebuilt and the cache replaced.
/// </remarks>
public sealed partial class TranslationStore
{
    /// <summary>Cache file name in the plugin config directory.</summary>
    public const string CacheFileName = "Sinophone.index.bin";

    /// <summary>
    /// Bumped when the shape or meaning of the index changes, so an old cache is
    /// rebuilt instead of read.
    /// </summary>
    internal const int CacheFormatVersion = 11;

    private static readonly TimeSpan StaleTempFileMaxAge = TimeSpan.FromMinutes(5);

    private static ReadOnlySpan<byte> CacheMagic => "SNPHIDX1"u8;

    /// <summary>
    /// Loads the index cache when it was built for the same inputs. Returns false
    /// when the file is missing, stale, or unreadable; the caller then builds the
    /// store from the artifacts.
    /// </summary>
    internal static bool TryLoadCache(
        string path,
        string expectedKey,
        IReadOnlyList<ISheetDescriptor> descriptors,
        PluginLog log,
        Func<string, string> displayResolver,
        Func<string?>? playerName,
        out TranslationStore? store)
    {
        store = null;

        if (!File.Exists(path))
        {
            log.Debug("No index cache; the index will be built.");
            return false;
        }

        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var file = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                1 << 20);
            using var reader = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);

            if (!reader.ReadBytes(CacheMagic.Length).AsSpan().SequenceEqual(CacheMagic)
                || reader.ReadInt32() != CacheFormatVersion)
            {
                log.Debug("Ignoring an index cache with a different format.");
                return false;
            }

            if (!string.Equals(reader.ReadString(), expectedKey, StringComparison.Ordinal))
            {
                log.Debug("The index cache was built for other inputs; rebuilding the index.");
                return false;
            }

            var rawVariant = reader.ReadInt32();
            if (!Enum.IsDefined(typeof(ChineseVariant), rawVariant))
            {
                log.Warning("Ignoring an index cache with an invalid variant value ({Variant}).", rawVariant);
                return false;
            }

            var primaryVariant = (ChineseVariant)rawVariant;
            var usedFallback = reader.ReadBoolean();

            var result = new TranslationStore(
                primaryVariant,
                usedFallback,
                descriptors,
                displayResolver,
                displayResolver,
                playerName,
                log);

            var internPool = new Dictionary<string, string>(StringComparer.Ordinal);
            result.ReadCacheBody(reader, internPool);

            if (file.Position != file.Length)
            {
                log.Warning(
                    "Ignoring an index cache with trailing bytes ({Position} != {Length}).",
                    file.Position,
                    file.Length);
                return false;
            }

            stopwatch.Stop();
            log.Debug(
                "Loaded the index cache in {Elapsed} ms: {Text:N0} dialogue and {Name:N0} name entries.",
                stopwatch.ElapsedMilliseconds, result.TextEntryCount, result.NameEntryCount);

            store = result;
            return true;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "Could not read the index cache; rebuilding the index.");
            return false;
        }
    }

    /// <summary>
    /// Writes the finished index next to the data files. A failure is logged and
    /// otherwise ignored, because a missing cache only costs a rebuild.
    /// </summary>
    internal static void SaveCache(string path, string key, TranslationStore store, PluginLog log)
    {
        // A settings change can start a new build before the old one finishes. A unique
        // temporary name keeps the two saves from deleting each other's file.
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var writer = new BinaryWriter(file, Encoding.UTF8))
            {
                writer.Write(CacheMagic);
                writer.Write(CacheFormatVersion);
                writer.Write(key);
                writer.Write((int)store.PrimaryVariant);
                writer.Write(store.UsedFallback);
                store.WriteCacheBody(writer);
            }

            File.Move(temporary, path, overwrite: true);
            PruneStaleTemporaryFiles(path, StaleTempFileMaxAge);
            log.Debug("Saved the index cache to {Path}.", path);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "Could not save the index cache.");
            TryDeleteCache(temporary);
        }
    }

    internal static void PruneStaleTemporaryFiles(string cachePath, TimeSpan maxAge)
    {
        try
        {
            var directory = Path.GetDirectoryName(cachePath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return;

            var cutoffUtc = DateTime.UtcNow - maxAge;
            var pattern = Path.GetFileName(cachePath) + ".*.tmp";
            foreach (var stalePath in Directory.EnumerateFiles(directory, pattern))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(stalePath) <= cutoffUtc)
                        File.Delete(stalePath);
                }
                catch (Exception)
                {
                }
            }
        }
        catch (Exception)
        {
        }
    }

    private static void TryDeleteCache(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
            // A leftover temporary file is harmless; the next save overwrites it. This runs
            // inside the save's catch block, so it must not throw and fault the index build.
        }
    }

    private void WriteCacheBody(BinaryWriter writer)
    {
        _dialogue.WriteTo(writer);
        _names.WriteTo(writer);
        _addon.WriteTo(writer);
        _scripts.WriteTo(writer);

        writer.Write(_styleLookup.Count);
        foreach (var (key, style) in _styleLookup)
        {
            writer.Write(key);
            IndexCacheFormat.WriteNullableUshort(writer, style.ForegroundKey);
            IndexCacheFormat.WriteNullableUshort(writer, style.GlowKey);
        }

        writer.Write(_rowLookup.Count);
        foreach (var ((sheet, rowId, field), slots) in _rowLookup)
        {
            writer.Write(sheet);
            writer.Write(rowId);
            writer.Write(field);
            writer.Write(slots.Length);

            foreach (var slot in slots)
            {
                writer.Write(slot is not null);
                if (slot is not null)
                    writer.Write(slot);
            }
        }
    }

    private void ReadCacheBody(BinaryReader reader, Dictionary<string, string>? internPool = null)
    {
        _dialogue.ReadFrom(reader, internPool);
        _names.ReadFrom(reader, internPool);
        _addon.ReadFrom(reader, internPool);
        _scripts.ReadFrom(reader, internPool);

        var count = IndexCacheFormat.ReadCount(reader, IndexCacheFormat.MaxEntries, minBytesPerItem: 3);
        _styleLookup.EnsureCapacity(_styleLookup.Count + count);
        for (var i = 0; i < count; i++)
        {
            var key = reader.ReadString();
            var foreground = IndexCacheFormat.ReadNullableUshort(reader);
            var glow = IndexCacheFormat.ReadNullableUshort(reader);
            _styleLookup.Add(key, new UiTextStyle(foreground, glow));
        }

        count = IndexCacheFormat.ReadCount(reader, IndexCacheFormat.MaxEntries, minBytesPerItem: 10);
        _rowLookup.EnsureCapacity(_rowLookup.Count + count);
        for (var i = 0; i < count; i++)
        {
            var sheet = IndexCacheFormat.ReadInternedString(reader, internPool);
            var rowId = reader.ReadUInt32();
            var field = IndexCacheFormat.ReadInternedString(reader, internPool);
            var slotCount = IndexCacheFormat.ReadCount(reader, IndexCacheFormat.MaxRowSlots, minBytesPerItem: 1);
            var slots = new string[slotCount];

            for (var j = 0; j < slots.Length; j++)
                slots[j] = reader.ReadBoolean() ? reader.ReadString() : null!;

            _rowLookup.Add((sheet, rowId, field), slots);
        }
    }
}
