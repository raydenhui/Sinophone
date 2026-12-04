using Sinophone.DataPrep;
using Sinophone.Native;

namespace Sinophone.Tests;

public class NativePackCommandTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"sinophone-native-{Guid.NewGuid():N}");

    public NativePackCommandTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void RunWritesAPackWithTheRequestedSheet()
    {
        File.WriteAllText(
            Path.Combine(_directory, "DefaultTalk.csv"),
            """
            key,0,1
            #,Text,Other
            int32,str,str
            10,你好,世界
            11,0,0
            """);

        var output = Path.Combine(_directory, "Sinophone.native.cn.json.gz");
        var code = NativePackCommand.Run(_directory, output, "CN", "test", ["DefaultTalk"]);

        Assert.Equal(0, code);
        var artifact = NativePack.LoadFile(output);
        Assert.Equal(["你好", "世界"], artifact.Sheets["DefaultTalk"].Rows["10"]);
        Assert.Single(artifact.Sheets["DefaultTalk"].Rows);
    }

    [Fact]
    public void RunFailsForAMissingSheet()
    {
        var output = Path.Combine(_directory, "Sinophone.native.cn.json.gz");

        var code = NativePackCommand.Run(_directory, output, "CN", "test", ["Missing"]);

        Assert.Equal(2, code);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void RunCanSkipASheetMissingFromTheDump()
    {
        File.WriteAllText(
            Path.Combine(_directory, "DefaultTalk.csv"),
            """
            key,0
            #,Text
            int32,str
            10,你好
            """);

        var output = Path.Combine(_directory, "Sinophone.native.cn.json.gz");
        var code = NativePackCommand.Run(
            _directory, output, "CN", "test", ["DefaultTalk", "Missing"], allowMissing: true);

        Assert.Equal(0, code);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void RunCanAddScriptPagesFromASeparateRoot()
    {
        var roots = Path.Combine(_directory, "roots");
        var scripts = Path.Combine(_directory, "scripts");
        Directory.CreateDirectory(Path.Combine(roots, "root"));
        Directory.CreateDirectory(Path.Combine(scripts, "quest", "001"));
        File.WriteAllText(
            Path.Combine(roots, "root", "DefaultTalk.csv"),
            """
            key,0
            #,Text
            int32,str
            10,你好
            """);
        File.WriteAllText(
            Path.Combine(scripts, "quest", "001", "Example_00001.csv"),
            """
            key,0,1
            #,,
            int32,str,str
            0,TEXT_EXAMPLE_00001,你好
            """);

        var output = Path.Combine(_directory, "Sinophone.native.cn.json.gz");
        var code = NativePackCommand.Run(
            Path.Combine(roots, "root"),
            output,
            "CN",
            "test",
            ["DefaultTalk"],
            allowMissing: false,
            scriptSourceDirectory: scripts,
            includeScripts: true);

        Assert.Equal(0, code);
        var artifact = NativePack.LoadFile(output);
        var script = artifact.Sheets["quest/001/Example_00001"];
        Assert.Equal(["Column0", "Column1"], script.Columns.Select(column => column.Name));
        Assert.Equal(["TEXT_EXAMPLE_00001", "你好"], script.Rows["0"]);
    }

    [Fact]
    public void RunSkipsAQuestSheetWithOnlyScriptColumns()
    {
        // Quest columns from 50 onward are script instructions. A source with no Name column has
        // no display text, so the pack must refuse to write an empty sheet.
        File.WriteAllText(
            Path.Combine(_directory, "Quest.csv"),
            """
            key,50
            #,Script{Instruction}[0]
            int32,str
            1,opcode
            """);

        var output = Path.Combine(_directory, "Sinophone.native.cn.json.gz");
        var code = NativePackCommand.Run(_directory, output, "CN", "test", ["Quest"]);

        Assert.Equal(2, code);
        Assert.False(File.Exists(output));
    }
}
