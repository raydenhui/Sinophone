namespace Sinophone.Data;

/// <summary>
/// Shared primitives for the index cache. Each index writes its own state, so the format sits
/// next to the collections it describes.
/// </summary>
internal static class IndexCacheFormat
{
    public const int MaxEntries = 2_000_000;
    public const int MaxSmallCollection = 100_000;
    public const int MaxRowSlots = 256;
    public const int MaxSubItems = 10_000;

    public static int ReadCount(BinaryReader reader, int maxAllowed = MaxEntries, int minBytesPerItem = 1)
    {
        var count = reader.ReadInt32();
        if (count < 0 || count > maxAllowed)
            throw new InvalidDataException($"Index cache count {count} is out of bounds (0..{maxAllowed}).");

        if (minBytesPerItem > 0 && reader.BaseStream.CanSeek)
        {
            var remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if ((long)count * minBytesPerItem > remaining)
                throw new InvalidDataException($"Index cache count {count} exceeds remaining stream length ({remaining}).");
        }

        return count;
    }

    public static string ReadInternedString(BinaryReader reader, Dictionary<string, string>? pool)
    {
        var value = reader.ReadString();
        if (pool is null || value.Length == 0)
            return value;

        if (pool.TryGetValue(value, out var interned))
            return interned;

        pool[value] = value;
        return value;
    }

    public static void WriteStrings(BinaryWriter writer, Dictionary<string, string> map)
    {
        writer.Write(map.Count);
        foreach (var (key, value) in map)
        {
            writer.Write(key);
            writer.Write(value);
        }
    }

    public static void ReadStrings(
        BinaryReader reader,
        Dictionary<string, string> map,
        Dictionary<string, string>? internKeys = null,
        Dictionary<string, string>? internValues = null)
    {
        var count = ReadCount(reader, MaxEntries, minBytesPerItem: 2);
        map.EnsureCapacity(map.Count + count);
        for (var i = 0; i < count; i++)
            map.Add(ReadInternedString(reader, internKeys), ReadInternedString(reader, internValues));
    }

    public static void WriteStringSet(BinaryWriter writer, HashSet<string> set)
    {
        writer.Write(set.Count);
        foreach (var value in set)
            writer.Write(value);
    }

    public static void ReadStringSet(
        BinaryReader reader,
        HashSet<string> set,
        Dictionary<string, string>? internPool = null)
    {
        var count = ReadCount(reader, MaxEntries, minBytesPerItem: 1);
        set.EnsureCapacity(set.Count + count);
        for (var i = 0; i < count; i++)
            set.Add(ReadInternedString(reader, internPool));
    }

    public static void WriteNullableUshort(BinaryWriter writer, ushort? value)
    {
        writer.Write(value.HasValue);
        if (value.HasValue)
            writer.Write(value.Value);
    }

    public static ushort? ReadNullableUshort(BinaryReader reader)
        => reader.ReadBoolean() ? reader.ReadUInt16() : null;
}
