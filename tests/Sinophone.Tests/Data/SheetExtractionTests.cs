using Sinophone.Data;

namespace Sinophone.Tests;

public class SheetExtractionTests
{
    [Fact]
    public void Extract_DeduplicatesRowsAcrossPrimaryAndFallbackAndSkipsInvalidRows()
    {
        var primary = new TranslationArtifact
        {
            Language = "TC",
            Sheets =
            {
                ["DefaultTalk"] = new()
                {
                    ["1"] = new() { ["Text"] = ["主繁體一"] },
                    ["not-a-number"] = new() { ["Text"] = ["壞鍵"] },
                    ["2"] = new() { ["Text"] = [] },
                },
            },
        };
        var fallback = new TranslationArtifact
        {
            Language = "CN",
            Sheets =
            {
                ["DefaultTalk"] = new()
                {
                    ["1"] = new() { ["Text"] = ["備援簡體一"] },
                    ["3"] = new() { ["Text"] = ["備援簡體三"] },
                },
            },
        };

        var extractedIds = new List<uint>();
        var descriptor = new CountingParameterizedDescriptor(
            "DefaultTalk",
            "Text",
            new Dictionary<uint, string[]>
            {
                [1] = ["Line one."],
                [2] = ["Line two."],
                [3] = ["Line three."],
            },
            templates: null,
            extractedIds);

        var extraction = new SheetExtraction(
            new ParsedArtifacts(ChineseVariant.Traditional, primary, fallback),
            [descriptor]);

        while (!extraction.IsComplete)
            extraction.Extract(TimeSpan.Zero);

        // Row 1 appeared in both primary and fallback, so TryExtract must run only once for it.
        // Row "not-a-number" and row 2 (empty array) must be skipped completely.
        Assert.Equal([1u, 3u], extractedIds);
        Assert.Equal(2, extraction.RowCount);
        Assert.True(extraction.TryGet("DefaultTalk", "Text", 1, out var row1));
        Assert.Equal("Line one.", row1.EnglishSlots[0][0]);
        Assert.True(extraction.TryGet("DefaultTalk", "Text", 3, out var row3));
        Assert.Equal("Line three.", row3.EnglishSlots[0][0]);
        Assert.False(extraction.TryGet("DefaultTalk", "Text", 2, out _));
    }

    [Fact]
    public void Extract_CapturesParameterizedTemplatesAcrossMultipleDescriptors()
    {
        var primary = new TranslationArtifact
        {
            Language = "TC",
            Sheets =
            {
                ["Addon"] = new()
                {
                    ["100"] = new() { ["Text"] = ["支付IntegerParameter(1)金幣？"] },
                    ["101"] = new() { ["Text"] = ["確定"] },
                },
                ["ENpcResident"] = new()
                {
                    ["5"] = new() { ["Singular"] = ["穆恩"] },
                },
            },
        };

        var expectedTemplate = new AddonParameterTemplate($"Pay {ScriptTextTemplate.Wildcard} gil?", [1]);
        var addonDescriptor = new CountingParameterizedDescriptor(
            "Addon",
            "Text",
            new Dictionary<uint, string[]>
            {
                [100] = ["Pay 0 gil?"],
                [101] = ["Yes"],
            },
            new Dictionary<uint, AddonParameterTemplate>
            {
                [100] = expectedTemplate,
            },
            []);
        var npcDescriptor = new FakeSheetDescriptor(
            "ENpcResident",
            "Singular",
            isNameSheet: true,
            new Dictionary<uint, string[]> { [5] = ["Mother Miounne"] });

        var extraction = new SheetExtraction(
            new ParsedArtifacts(ChineseVariant.Traditional, primary, fallback: null),
            [addonDescriptor, npcDescriptor]);

        while (!extraction.IsComplete)
            extraction.Extract(TimeSpan.Zero);

        Assert.Equal(3, extraction.RowCount);
        Assert.True(extraction.TryGet("Addon", "Text", 100, out var row100));
        Assert.Equal(expectedTemplate, row100.ParameterTemplate);

        Assert.True(extraction.TryGet("Addon", "Text", 101, out var row101));
        Assert.Null(row101.ParameterTemplate);

        Assert.True(extraction.TryGet("ENpcResident", "Singular", 5, out var row5));
        Assert.Equal("Mother Miounne", row5.EnglishSlots[0][0]);
        Assert.Null(row5.ParameterTemplate);
    }

    [Fact]
    public void Load_IndexesTwoFieldsOfTheSameSheet()
    {
        var nameDescriptor = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]> { [1] = ["Potion"] });
        var descriptionDescriptor = new FakeSheetDescriptor("Item", "Description", false,
            new Dictionary<uint, string[]> { [1] = ["A restorative."] });

        const string json = """
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test","Sheets":{"Item":{"1":{"Name":["藥水"],"Description":["恢復藥。"]}}}}
            """;

        var store = TranslationStore.Load(
            [nameDescriptor, descriptionDescriptor],
            ChineseVariant.Traditional,
            false,
            _ => ArtifactTestBuilder.ToGzipStream(json),
            new FakePluginLog());

        Assert.NotNull(store);
        Assert.True(store.TryGetName("Potion", out var name));
        Assert.Equal("藥水", name);
        Assert.True(store.TryGetDialogue("A restorative.", out var description));
        Assert.Equal("恢復藥。", description);
    }

    [Fact]
    public void Load_SkipsFieldWhenTheArtifactDoesNotHaveIt()
    {
        var nameDescriptor = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]> { [1] = ["Potion"] });
        var descriptionDescriptor = new FakeSheetDescriptor("Item", "Description", false,
            new Dictionary<uint, string[]> { [1] = ["A restorative."] });

        const string json = """
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test","Sheets":{"Item":{"1":{"Name":["藥水"]}}}}
            """;

        var store = TranslationStore.Load(
            [nameDescriptor, descriptionDescriptor],
            ChineseVariant.Traditional,
            false,
            _ => ArtifactTestBuilder.ToGzipStream(json),
            new FakePluginLog());

        Assert.NotNull(store);
        Assert.True(store.TryGetName("Potion", out _));
        Assert.False(store.TryGetDialogue("A restorative.", out _));
    }

    private sealed class CountingParameterizedDescriptor(
        string name,
        string fieldName,
        Dictionary<uint, string[]> rows,
        Dictionary<uint, AddonParameterTemplate>? templates,
        List<uint> extractedIds) : ISheetDescriptor, IParameterizedTemplateDescriptor
    {
        public string Name => name;

        public string FieldName => fieldName;

        public bool IsNameSheet => false;

        public bool TryExtract(uint rowId, out IReadOnlyList<IReadOnlyList<string>> texts)
        {
            extractedIds.Add(rowId);
            if (rows.TryGetValue(rowId, out var slots))
            {
                texts = slots.Select(s => (IReadOnlyList<string>)[s]).ToArray();
                return true;
            }

            texts = [];
            return false;
        }

        public bool TryBuildTemplate(uint rowId, out AddonParameterTemplate template)
        {
            if (templates is not null && templates.TryGetValue(rowId, out var built))
            {
                template = built;
                return true;
            }

            template = null!;
            return false;
        }
    }

    [Fact]
    public void Extract_YieldsAfterCollectRowsWhenBudgetIsZero()
    {
        var primary = new TranslationArtifact
        {
            Language = "TC",
            Sheets =
            {
                ["DefaultTalk"] = new()
                {
                    ["1"] = new() { ["Text"] = ["一"] },
                    ["2"] = new() { ["Text"] = ["二"] },
                },
            },
        };

        var extractedIds = new List<uint>();
        var descriptor = new CountingParameterizedDescriptor(
            "DefaultTalk",
            "Text",
            new Dictionary<uint, string[]> { [1] = ["One"], [2] = ["Two"] },
            templates: null,
            extractedIds);

        var extraction = new SheetExtraction(
            new ParsedArtifacts(ChineseVariant.Traditional, primary, fallback: null),
            [descriptor]);

        // First slice plans the sheet's row ids and yields before extracting any row.
        extraction.Extract(TimeSpan.Zero);
        Assert.Empty(extractedIds);
        Assert.False(extraction.IsComplete);

        extraction.Extract(TimeSpan.Zero);
        Assert.Equal([1u], extractedIds);
        Assert.False(extraction.IsComplete);

        extraction.Extract(TimeSpan.Zero);
        Assert.Equal([1u, 2u], extractedIds);
        Assert.True(extraction.IsComplete);
    }

    [Fact]
    public void Extract_UsesCombinedTryExtractWithTemplateWithoutSeparateTryBuildTemplate()
    {
        var primary = new TranslationArtifact
        {
            Language = "TC",
            Sheets =
            {
                ["Addon"] = new()
                {
                    ["10"] = new() { ["Text"] = ["支付IntegerParameter(1)金幣？"] },
                },
            },
        };
        var expected = new AddonParameterTemplate($"Pay {ScriptTextTemplate.Wildcard} gil?", [1]);
        var descriptor = new TrackingCombinedDescriptor("Addon", "Text", expected);

        var extraction = new SheetExtraction(
            new ParsedArtifacts(ChineseVariant.Traditional, primary, fallback: null),
            [descriptor]);

        extraction.Extract(TimeSpan.MaxValue);

        Assert.Equal(1, descriptor.CombinedCalls);
        Assert.Equal(0, descriptor.SeparateExtractCalls);
        Assert.Equal(0, descriptor.SeparateTemplateCalls);
        Assert.True(extraction.TryGet("Addon", "Text", 10, out var row));
        Assert.Equal(expected, row.ParameterTemplate);
    }

    private sealed class TrackingCombinedDescriptor(
        string name,
        string fieldName,
        AddonParameterTemplate template) : IParameterizedTemplateDescriptor
    {
        public string Name => name;
        public string FieldName => fieldName;
        public bool IsNameSheet => false;
        public int CombinedCalls { get; private set; }
        public int SeparateExtractCalls { get; private set; }
        public int SeparateTemplateCalls { get; private set; }

        public bool TryExtract(uint rowId, out IReadOnlyList<IReadOnlyList<string>> texts)
        {
            SeparateExtractCalls++;
            texts = [["Pay 0 gil?"]];
            return true;
        }

        public bool TryBuildTemplate(uint rowId, out AddonParameterTemplate built)
        {
            SeparateTemplateCalls++;
            built = template;
            return true;
        }

        public bool TryExtractWithTemplate(
            uint rowId,
            out IReadOnlyList<IReadOnlyList<string>> texts,
            out AddonParameterTemplate? built)
        {
            CombinedCalls++;
            texts = [["Pay 0 gil?"]];
            built = template;
            return true;
        }
    }
}
