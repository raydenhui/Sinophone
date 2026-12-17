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
}
