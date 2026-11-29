using System.Text;

namespace Sinophone.Tests;

/// <summary>
/// Writes a file into a TTMP2 data stream the way TexTools does: the data blob is an SqPack
/// container, and each entry is a file header, a block table and its blocks. A pack whose data
/// were a flat blob is not a pack the game can use, so tests must build the real shape.
/// </summary>
internal static class SqPackTestWriter
{
    private const uint StandardFileType = 2;
    private const uint UncompressedBlock = 32000;
    private const int FileInfoSize = 0x18;
    private const int BlockInfoSize = 8;
    private const int BlockHeaderSize = 0x10;

    /// <summary>Appends one file and returns the offset and size a manifest entry needs.</summary>
    internal static (long Offset, long Size) WriteFile(Stream data, ReadOnlySpan<byte> payload)
    {
        var start = data.Position;
        var headerSize = FileInfoSize + BlockInfoSize;
        var blockSize = BlockHeaderSize + payload.Length;

        using var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true);
        writer.Write((uint)headerSize);       // SqPackFileInfo.Size
        writer.Write(StandardFileType);       // SqPackFileInfo.Type
        writer.Write((uint)payload.Length);    // RawFileSize
        writer.Write(0u);                      // unknown
        writer.Write(0u);                      // unknown
        writer.Write(1u);                      // NumberOfBlocks
        writer.Write(0u);                      // DatStdFileBlockInfos.Offset
        writer.Write((ushort)blockSize);       // CompressedSize, includes the header
        writer.Write((ushort)payload.Length);  // UncompressedSize
        writer.Write((uint)blockSize);         // DatBlockHeader.Size
        writer.Write(0u);                      // unknown
        writer.Write(UncompressedBlock);       // DatBlockType
        writer.Write((uint)payload.Length);    // BlockDataSize
        writer.Write(payload);
        writer.Flush();

        return (start, data.Position - start);
    }
}
