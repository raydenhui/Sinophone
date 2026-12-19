using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class GameFileRedirectResolverTests
{
    [Fact]
    public void Resolve_NormalizesSlashesAndCaseAndSupportsClear()
    {
        var resolver = new GameFileRedirectResolver();
        Assert.Equal(0, resolver.Count);
        Assert.Null(resolver.Resolve("exd/DefaultTalk_0_en.exd"));
        Assert.Null(resolver.Resolve(string.Empty));

        resolver.Update(new Dictionary<string, string>
        {
            [@"EXD\DefaultTalk_0_en.exd"] = @"C:\pages\DefaultTalk_0_en.exd",
            ["exd/quest/000/Cls_00001_0_en.exd"] = @"C:\pages\Cls_00001_0_en.exd",
        });

        Assert.Equal(2, resolver.Count);
        Assert.Equal(@"C:\pages\DefaultTalk_0_en.exd", resolver.Resolve("exd/defaulttalk_0_en.exd"));
        Assert.Equal(@"C:\pages\Cls_00001_0_en.exd", resolver.Resolve(@"EXD\QUEST\000\CLS_00001_0_EN.EXD"));
        Assert.Null(resolver.Resolve("exd/Item_0_en.exd"));

        resolver.Clear();
        Assert.Equal(0, resolver.Count);
        Assert.Null(resolver.Resolve("exd/defaulttalk_0_en.exd"));
    }

    [Fact]
    public async Task Update_ReplacesPreviousRoutesAtomicallyUnderConcurrentReads()
    {
        var resolver = new GameFileRedirectResolver();
        var setA = new Dictionary<string, string> { ["exd/Item_0_en.exd"] = @"C:\envA\Item_0_en.exd" };
        var setB = new Dictionary<string, string> { ["exd/Addon_0_en.exd"] = @"C:\envB\Addon_0_en.exd" };
        resolver.Update(setA);

        var writer = Task.Factory.StartNew(
            () =>
            {
                for (var i = 0; i < 500; i++)
                {
                    if (i % 5 == 0)
                        resolver.Clear();
                    else if (i % 2 == 0)
                        resolver.Update(setA);
                    else
                        resolver.Update(setB);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        var reader = Task.Factory.StartNew(
            () =>
            {
                while (!writer.IsCompleted)
                {
                    var item = resolver.Resolve("exd/item_0_en.exd");
                    if (item is not null)
                        Assert.Equal(@"C:\envA\Item_0_en.exd", item);

                    var addon = resolver.Resolve("exd/addon_0_en.exd");
                    if (addon is not null)
                        Assert.Equal(@"C:\envB\Addon_0_en.exd", addon);

                    Thread.Yield();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        await Task.WhenAll(writer, reader);
    }
}
