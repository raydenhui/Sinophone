using FFXIVClientStructs.FFXIV.Component.Excel;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public unsafe class ExdCacheReloaderTests
{
    [Fact]
    public void CountPinnedRingBufferRows_HandlesNullEmptyMixedRefCountsAndCycles()
    {
        Assert.Equal(0, ExdCacheReloader.CountPinnedRingBufferRows(null));

        var ring = new RingBufferExcelPageRowResolver
        {
            RowsAllocated = 0,
            RowsCapacity = 4,
        };
        ring.First.Next = (RingBufferExcelPageRowResolver.RowWrapperList*)&ring.Last;
        Assert.Equal(0, ExdCacheReloader.CountPinnedRingBufferRows(&ring));

        var node1 = new RingBufferExcelPageRowResolver.RowWrapperList();
        var node2 = new RingBufferExcelPageRowResolver.RowWrapperList();
        var node3 = new RingBufferExcelPageRowResolver.RowWrapperList();
        node1.RowWrapper.RefCount = 0;
        node2.RowWrapper.RefCount = 2;
        node3.RowWrapper.RefCount = 1;

        ring.RowsAllocated = 3;
        ring.First.Next = &node1;
        node1.LinkedList.Next = &node2;
        node2.LinkedList.Next = &node3;
        node3.LinkedList.Next = (RingBufferExcelPageRowResolver.RowWrapperList*)&ring.Last;

        Assert.Equal(2, ExdCacheReloader.CountPinnedRingBufferRows(&ring));

        // A cyclic ring with RefCount == 0 must terminate at maxSteps and fail closed (>= 1).
        var cycleA = new RingBufferExcelPageRowResolver.RowWrapperList();
        var cycleB = new RingBufferExcelPageRowResolver.RowWrapperList();
        cycleA.RowWrapper.RefCount = 0;
        cycleB.RowWrapper.RefCount = 0;
        cycleA.LinkedList.Next = &cycleB;
        cycleB.LinkedList.Next = &cycleA;

        var cyclicRing = new RingBufferExcelPageRowResolver
        {
            RowsAllocated = 2,
            RowsCapacity = 2,
        };
        cyclicRing.First.Next = &cycleA;

        Assert.True(ExdCacheReloader.CountPinnedRingBufferRows(&cyclicRing) >= 1);
    }

    [Fact]
    public void CountPinnedRingBufferRows_HandlesZeroCapacityAndAllUnpinnedBoundary()
    {
        var zeroCap = new RingBufferExcelPageRowResolver
        {
            RowsAllocated = 0,
            RowsCapacity = 0,
        };
        zeroCap.First.Next = (RingBufferExcelPageRowResolver.RowWrapperList*)&zeroCap.Last;
        Assert.Equal(0, ExdCacheReloader.CountPinnedRingBufferRows(&zeroCap));

        // Exact capacity boundary with all rows unpinned returns 0.
        var n1 = new RingBufferExcelPageRowResolver.RowWrapperList();
        var n2 = new RingBufferExcelPageRowResolver.RowWrapperList();
        n1.RowWrapper.RefCount = 0;
        n2.RowWrapper.RefCount = 0;
        n1.LinkedList.Next = &n2;

        var fullUnpinned = new RingBufferExcelPageRowResolver
        {
            RowsAllocated = 2,
            RowsCapacity = 2,
        };
        fullUnpinned.First.Next = &n1;
        n2.LinkedList.Next = (RingBufferExcelPageRowResolver.RowWrapperList*)&fullUnpinned.Last;

        Assert.Equal(0, ExdCacheReloader.CountPinnedRingBufferRows(&fullUnpinned));

        // Single pinned row at tail still counts as 1.
        n2.RowWrapper.RefCount = 3;
        Assert.Equal(1, ExdCacheReloader.CountPinnedRingBufferRows(&fullUnpinned));

        // Null next pointer terminates cleanly without crashing.
        n1.LinkedList.Next = null;
        n1.RowWrapper.RefCount = 1;
        Assert.Equal(1, ExdCacheReloader.CountPinnedRingBufferRows(&fullUnpinned));
    }

    [Fact]
    public void ExcelSheetRowCapacityOffset_MatchesClientStructsCachedAllocatedRowCount()
    {
        var field = typeof(FFXIVClientStructs.FFXIV.Common.Component.Excel.ExcelSheet).GetField(
            "CachedAllocatedRowCount",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        Assert.NotNull(field);
        var offset = field!.GetCustomAttributes(typeof(System.Runtime.InteropServices.FieldOffsetAttribute), false)
            .Cast<System.Runtime.InteropServices.FieldOffsetAttribute>()
            .Single();
        Assert.Equal(ExdCacheReloader.ExcelSheetRowCapacityOffset, offset.Value);
    }
}
