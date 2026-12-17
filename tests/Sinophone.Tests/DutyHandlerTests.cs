using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Unit and real allocated-ATK-node tests for <see cref="DutyTextPolicy"/> and
/// <see cref="DutyHandler"/> covering independent gating, bilingual formatting, affix preservation,
/// dynamic <c>ContentsFinder</c> description matching, <c>ContentsFinderConfirm</c> queue pops,
/// <c>ContentsInfo</c>, and mandatory <c>PostDraw</c> English restoration + player-comment/leader
/// protection on <c>LookingForGroupDetail</c> and <c>LookingForGroup</c>.
/// </summary>
public sealed unsafe class DutyHandlerTests : IDisposable
{
    private readonly List<nint> _allocations = [];
    private readonly Dictionary<nint, byte[]> _nodeBuffers = [];
    private int _setTextCalls;
    private int _resizeCalls;

    public void Dispose()
    {
        foreach (var ptr in _allocations)
            NativeMemory.Free((void*)ptr);
        _allocations.Clear();
    }

    [Theory]
    [InlineData("天然要害沙斯塔夏溶洞", "Sastasha", false, "天然要害沙斯塔夏溶洞")]
    [InlineData("天然要害沙斯塔夏溶洞", "Sastasha", true, "天然要害沙斯塔夏溶洞 (Sastasha)")]
    [InlineData("天然要害沙斯塔夏溶洞", "  Sastasha  ", true, "天然要害沙斯塔夏溶洞 (Sastasha)")]
    [InlineData("天然要害沙斯塔夏溶洞", "", true, "天然要害沙斯塔夏溶洞")]
    [InlineData("Same", "Same", true, "Same")]
    public void FormatDutyName_RespectsShowEnglish(string cn, string en, bool showEnglish, string expected)
        => Assert.Equal(expected, DutyTextPolicy.FormatDutyName(cn, en, showEnglish));

    [Theory]
    [InlineData("The Bowl of Embers (Hard)", "", "The Bowl of Embers (Hard)", "")]
    [InlineData("Lv. 90 The Dead Ends", "Lv. 90 ", "The Dead Ends", "")]
    [InlineData("\uE0BE iLv 650 Anabaseios: The Twelfth Circle (Savage)", "\uE0BE iLv 650 ", "Anabaseios: The Twelfth Circle (Savage)", "")]
    [InlineData("[iLv 680] Everkeep (Extreme) 00:45", "[iLv 680] ", "Everkeep (Extreme)", " 00:45")]
    [InlineData("• Sastasha (0/1)", "• ", "Sastasha", " (0/1)")]
    public void SplitAffixes_PreservesBadgesAndTimersWhileKeepingDifficultyTagsIntact(
        string input,
        string expectedPrefix,
        string expectedCore,
        string expectedSuffix)
    {
        var (prefix, core, suffix) = DutyTextPolicy.SplitAffixes(input);
        Assert.Equal(expectedPrefix, prefix);
        Assert.Equal(expectedCore, core);
        Assert.Equal(expectedSuffix, suffix);
        Assert.Equal(input, prefix + core + suffix);
    }

    [Fact]
    public void MatchesSelectedDescription_NormalizesWhitespaceAndLineEndings()
    {
        Assert.True(DutyTextPolicy.MatchesSelectedDescription(
            "  A sea cave off the coast\r\nof Western La Noscea. ",
            "A sea cave off the coast\nof Western   La Noscea."));
        Assert.False(DutyTextPolicy.MatchesSelectedDescription("Sastasha", "A sea cave off the coast."));
        Assert.False(DutyTextPolicy.MatchesSelectedDescription("", "A sea cave off the coast."));
    }

    [Fact]
    public void RequiresPostDrawRestore_IsTrueOnlyForPartyFinderAddons()
    {
        Assert.True(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.LookingForGroupAddon));
        Assert.True(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.LookingForGroupDetailAddon));
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.ContentsFinderAddon));
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.ContentsFinderConfirmAddon));
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.ContentsInfoAddon));
    }

    [Fact]
    public void LookingForGroupDetail_AllocatedAtkNodes_SwapsDutyNameRestoresOnPostDrawAndNeverTouchesCommentOrLeader()
    {
        var (surfaceLookup, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonLookingForGroupDetail>();
        var root = Alloc<AtkResNode>();
        var dutyNode = AllocTextNode("The Bowl of Embers (Hard)", width: 360, height: 22);
        var locationNode = AllocTextNode("Limsa Lominsa Lower Decks", width: 200, height: 20);
        // Deliberately put a REAL duty name into PartyLeaderTextNode and a REAL duty description
        // into DescriptionTextNode to prove they are NEVER touched even if text collides!
        var leaderNode = AllocTextNode("Sastasha", width: 160, height: 20);
        var commentNode = AllocTextNode("A sea cave off the coast of Western La Noscea.", width: 280, height: 60,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)dutyNode;
        dutyNode->AtkResNode.NextSiblingNode = (AtkResNode*)locationNode;
        locationNode->AtkResNode.NextSiblingNode = (AtkResNode*)leaderNode;
        leaderNode->AtkResNode.NextSiblingNode = (AtkResNode*)commentNode;

        addon->DutyNameTextNode = dutyNode;
        addon->LocationTextNode = locationNode;
        addon->PartyLeaderTextNode = leaderNode;
        addon->DescriptionTextNode = commentNode;

        var swapped = DutyHandler.TranslateLookingForGroupDetailCore(
            swapper,
            addon,
            lastViewedDutyId: 292u,
            dutyLookup,
            surfaceLookup,
            translateNames: true,
            showEnglish: true,
            translateLocationPlace: true,
            mapShowEnglish: false);

        Assert.True(swapped);
        Assert.Equal("伊弗利特殲滅戰 (The Bowl of Embers (Hard))", ReadNodeText(dutyNode));
        Assert.Equal("利姆薩·羅敏薩下層甲板", ReadNodeText(locationNode));
        // CRITICAL GUARD: PartyLeaderTextNode & DescriptionTextNode are NEVER touched!
        Assert.Equal("Sastasha", ReadNodeText(leaderNode));
        Assert.Equal("A sea cave off the coast of Western La Noscea.", ReadNodeText(commentNode));

        var resizeCallsAfterInitial = _resizeCalls;

        // PostDraw MUST restore exact original English bytes + dimensions for SimpleTweaks EchoPartyFinder!
        swapper.RestoreAfterDraw(DutyTextPolicy.LookingForGroupDetailAddon, &addon->AtkUnitBase);
        Assert.Equal("The Bowl of Embers (Hard)", ReadNodeText(dutyNode));
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(locationNode));
        Assert.Equal((ushort)360, dutyNode->Width);
        Assert.Equal((ushort)22, dutyNode->Height);
        Assert.Equal("Sastasha", ReadNodeText(leaderNode));
        Assert.Equal("A sea cave off the coast of Western La Noscea.", ReadNodeText(commentNode));

        // Subsequent PreDraw/PostDraw frames re-apply and restore with ZERO extra resize calls.
        for (var frame = 0; frame < 3; frame++)
        {
            Assert.False(swapper.ApplyForDraw(DutyTextPolicy.LookingForGroupDetailAddon, &addon->AtkUnitBase));
            Assert.Equal("伊弗利特殲滅戰 (The Bowl of Embers (Hard))", ReadNodeText(dutyNode));
            Assert.Equal("利姆薩·羅敏薩下層甲板", ReadNodeText(locationNode));
            Assert.Equal("Sastasha", ReadNodeText(leaderNode));
            Assert.Equal("A sea cave off the coast of Western La Noscea.", ReadNodeText(commentNode));

            swapper.RestoreAfterDraw(DutyTextPolicy.LookingForGroupDetailAddon, &addon->AtkUnitBase);
            Assert.Equal("The Bowl of Embers (Hard)", ReadNodeText(dutyNode));
            Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(locationNode));
        }

        Assert.Equal(resizeCallsAfterInitial, _resizeCalls);
    }

    [Fact]
    public void LookingForGroup_AllocatedAtkNodes_SwapsOnlyDutyNamesAndRestoresOnPostDraw()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();
        var liveNodes = new HashSet<nint>();

        var addon = Alloc<AddonLookingForGroup>();
        var list = Alloc<AtkComponentList>();
        var listRoot = Alloc<AtkResNode>();
        var dutyRowNode = AllocTextNode("Sastasha", width: 200, height: 20);
        var playerCommentNode = AllocTextNode("Farm party, 2 chests, no salt", width: 240, height: 20);
        var multiLineCommentNode = AllocTextNode("Sastasha\nFast run", width: 240, height: 40);
        var leaderNode = AllocTextNode("Warrior Of Light", width: 160, height: 20);

        list->AtkResNode = listRoot;
        listRoot->ChildNode = (AtkResNode*)dutyRowNode;
        dutyRowNode->AtkResNode.NextSiblingNode = (AtkResNode*)playerCommentNode;
        playerCommentNode->AtkResNode.NextSiblingNode = (AtkResNode*)multiLineCommentNode;
        multiLineCommentNode->AtkResNode.NextSiblingNode = (AtkResNode*)leaderNode;
        addon->StandardViewList = list;

        var swapped = DutyHandler.TranslateLookingForGroupCore(
            swapper,
            addon,
            liveNodes,
            dutyLookup,
            translateNames: true,
            showEnglish: false);

        Assert.True(swapped);
        Assert.Equal("天然要害沙斯塔夏溶洞", ReadNodeText(dutyRowNode));
        // Player comments (single-line and multi-line) and leader names are untouched.
        Assert.Equal("Farm party, 2 chests, no salt", ReadNodeText(playerCommentNode));
        Assert.Equal("Sastasha\nFast run", ReadNodeText(multiLineCommentNode));
        Assert.Equal("Warrior Of Light", ReadNodeText(leaderNode));

        // PostDraw restores exact English bytes.
        swapper.RestoreAfterDraw(DutyTextPolicy.LookingForGroupAddon, &addon->AddonLookingForGroupBase.AtkUnitBase);
        Assert.Equal("Sastasha", ReadNodeText(dutyRowNode));

        // Next PreDraw re-applies Chinese cleanly.
        Assert.False(swapper.ApplyForDraw(DutyTextPolicy.LookingForGroupAddon, &addon->AddonLookingForGroupBase.AtkUnitBase));
        Assert.Equal("天然要害沙斯塔夏溶洞", ReadNodeText(dutyRowNode));
    }

    [Fact]
    public void LookingForGroupDetail_NarrowColumnEllipsis_RestoresFullUntruncatedEnglishOnPostDraw()
    {
        var (surfaceLookup, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonLookingForGroupDetail>();
        var dutyNode = AllocTextNode("The Bowl of Embers (Hard)", width: 160, height: 22);
        var locationNode = AllocTextNode("Limsa Lominsa Lower Decks", width: 200, height: 20);
        addon->DutyNameTextNode = dutyNode;
        addon->LocationTextNode = locationNode;

        // lastViewedDutyId = 0 exercises English fallback; translateLocationPlace = false leaves
        // PlaceName location untouched when Map is not in InGameText.
        Assert.True(DutyHandler.TranslateLookingForGroupDetailCore(
            swapper,
            addon,
            lastViewedDutyId: 0u,
            dutyLookup,
            surfaceLookup,
            translateNames: true,
            showEnglish: true,
            translateLocationPlace: false,
            mapShowEnglish: false));

        var rendered = ReadNodeText(dutyNode);
        Assert.StartsWith("伊弗利特殲滅戰", rendered, StringComparison.Ordinal);
        Assert.Contains("…", rendered, StringComparison.Ordinal);
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(locationNode));

        // PostDraw MUST restore full untruncated original English string!
        swapper.RestoreAfterDraw(DutyTextPolicy.LookingForGroupDetailAddon, &addon->AtkUnitBase);
        Assert.Equal("The Bowl of Embers (Hard)", ReadNodeText(dutyNode));
        Assert.Equal((ushort)160, dutyNode->Width);
    }

    [Fact]
    public void ContentsFinderConfirm_AllocatedAtkNodes_ResolvesPoppedRegularAndRouletteDuties()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonContentsFinderConfirm>();
        var root = Alloc<AtkResNode>();
        var dutyNode = AllocTextNode("Sastasha", width: 360, height: 22);
        var rouletteNode = AllocTextNode("Duty Roulette: Leveling", width: 360, height: 22);
        var statusNode = AllocTextNode("Awaiting other players...", width: 200, height: 20);

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)dutyNode;
        dutyNode->AtkResNode.NextSiblingNode = (AtkResNode*)rouletteNode;
        rouletteNode->AtkResNode.NextSiblingNode = (AtkResNode*)statusNode;
        addon->AtkTextNode228 = dutyNode;
        addon->AtkTextNode230 = rouletteNode;
        addon->AtkTextNode238 = statusNode;

        var popped = new ContentsId { ContentType = ContentsType.Regular, Id = 4u };
        var swapped = DutyHandler.TranslateContentsFinderConfirmCore(
            swapper,
            addon,
            popped,
            queuedRouletteId: 1,
            dutyLookup,
            translateNames: true,
            showEnglish: true);

        Assert.True(swapped);
        Assert.Equal("天然要害沙斯塔夏溶洞 (Sastasha)", ReadNodeText(dutyNode));
        Assert.Equal("隨機任務：練級 (Duty Roulette: Leveling)", ReadNodeText(rouletteNode));
        Assert.Equal("Awaiting other players...", ReadNodeText(statusNode));

        // Steady-state SyncForDraw keeps Chinese with zero extra SetText calls.
        var setTextCountBeforeSync = _setTextCalls;
        Assert.False(swapper.SyncForDraw(DutyTextPolicy.ContentsFinderConfirmAddon, &addon->AtkUnitBase));
        Assert.Equal(setTextCountBeforeSync, _setTextCalls);
    }

    [Fact]
    public void ContentsFinder_AllocatedAtkNodes_ResolvesListNamesAndDynamicSelectedDescriptionIndependently()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonContentsFinder>();
        var root = Alloc<AtkResNode>();
        var listRowNode = AllocTextNode("Lv. 15 Sastasha", width: 360, height: 20);
        var rouletteRowNode = AllocTextNode("Duty Roulette: Leveling", width: 360, height: 20);
        var descNode = AllocTextNode("A sea cave off the coast of Western La Noscea.", width: 280, height: 60,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var unrelatedNode = AllocTextNode("0/5 Selected", width: 120, height: 20);

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)listRowNode;
        listRowNode->AtkResNode.NextSiblingNode = (AtkResNode*)rouletteRowNode;
        rouletteRowNode->AtkResNode.NextSiblingNode = (AtkResNode*)descNode;
        descNode->AtkResNode.NextSiblingNode = (AtkResNode*)unrelatedNode;

        var listIds = new Dictionary<string, ContentsId>(StringComparer.OrdinalIgnoreCase)
        {
            ["Sastasha"] = new ContentsId { ContentType = ContentsType.Regular, Id = 4u },
            ["Duty Roulette: Leveling"] = new ContentsId { ContentType = ContentsType.Roulette, Id = 1u },
        };
        var selectedDuty = new ContentsId { ContentType = ContentsType.Regular, Id = 4u };

        // DutyDescriptions ONLY: description node discovered dynamically via Agent description text,
        // while duty names remain untouched!
        Assert.True(DutyHandler.TranslateContentsFinderCore(
            swapper,
            addon,
            selectedDuty,
            selectedEnglishDescription: "A sea cave off the coast of Western La Noscea.",
            listIds,
            dutyLookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false));

        Assert.Equal("Lv. 15 Sastasha", ReadNodeText(listRowNode));
        Assert.Equal("Duty Roulette: Leveling", ReadNodeText(rouletteRowNode));
        Assert.Equal("位於西拉諾西亞海岸的海蝕洞穴。", ReadNodeText(descNode));
        Assert.Equal("0/5 Selected", ReadNodeText(unrelatedNode));

        // Clear and run with BOTH Duties (bilingual) and DutyDescriptions enabled.
        swapper.ClearAddon(DutyTextPolicy.ContentsFinderAddon, &addon->AtkUnitBase);
        Assert.Equal("A sea cave off the coast of Western La Noscea.", ReadNodeText(descNode));

        Assert.True(DutyHandler.TranslateContentsFinderCore(
            swapper,
            addon,
            selectedDuty,
            selectedEnglishDescription: "A sea cave off the coast of Western La Noscea.",
            listIds,
            dutyLookup,
            translateNames: true,
            translateDescriptions: true,
            showEnglish: true));

        Assert.Equal("Lv. 15 天然要害沙斯塔夏溶洞 (Sastasha)", ReadNodeText(listRowNode));
        Assert.Equal("隨機任務：練級 (Duty Roulette: Leveling)", ReadNodeText(rouletteRowNode));
        Assert.Equal("位於西拉諾西亞海岸的海蝕洞穴。", ReadNodeText(descNode));
        Assert.Equal("0/5 Selected", ReadNodeText(unrelatedNode));
    }

    [Fact]
    public void ContentsInfo_AllocatedAtkNodes_TranslatesContentsNoteDeepDungeonAndDescriptions()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var noteTitle = AllocTextNode("Dungeon Master", width: 200, height: 20);
        var noteDesc = AllocTextNode("Complete 3 dungeons.", width: 240, height: 40,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var potdNode = AllocTextNode("The Palace of the Dead", width: 200, height: 20);

        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)noteTitle;
        noteTitle->AtkResNode.NextSiblingNode = (AtkResNode*)noteDesc;
        noteDesc->AtkResNode.NextSiblingNode = (AtkResNode*)potdNode;

        Assert.True(DutyHandler.TranslateContentsInfoCore(
            swapper,
            addon,
            dutyLookup,
            translateNames: true,
            translateDescriptions: true,
            showEnglish: false));

        Assert.Equal("迷宮挑戰", ReadNodeText(noteTitle));
        Assert.Equal("攻略任意迷宮3次。", ReadNodeText(noteDesc));
        Assert.Equal("死者宮殿", ReadNodeText(potdNode));
    }

    private static (NativeSurfaceLookup SurfaceLookup, DutyLookup DutyLookup) CreateSampleLookups()
    {
        var cfcExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 1000)], 1);
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 1000)], 1);
        var rouletteExh = NativeTestData.BuildExh(20, [0, 4, 8, 12, 16], [(0, 100)], 1);
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ContentFinderCondition.exh"] = cfcExh,
            ["exd/ContentFinderCondition_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (4u, NativeTestData.BuildPayload(12, [0, 4, 8], "d1d1", "天然要害沙斯塔夏溶洞", "沙斯塔夏溶洞"), 0),
                (292u, NativeTestData.BuildPayload(12, [0, 4, 8], "t1b1", "伊弗利特殲滅戰", "伊弗利特"), 0),
            ]),
            ["exd/ContentFinderConditionTransient.exh"] = singleColExh,
            ["exd/ContentFinderConditionTransient_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (4u, NativeTestData.BuildPayload(4, [0], "位於西拉諾西亞海岸的海蝕洞穴。"), 0),
            ]),
            ["exd/ContentRoulette.exh"] = rouletteExh,
            ["exd/ContentRoulette_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (1u, NativeTestData.BuildPayload(20, [0, 4, 8, 12, 16], "隨機任務：練級", "隨機任務", "", "從已開放的練級迷宮中隨機挑選。", "迷宮挑戰"), 0),
            ]),
            ["exd/ContentsNote.exh"] = twoColExh,
            ["exd/ContentsNote_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (10u, NativeTestData.BuildPayload(8, [0, 4], "迷宮挑戰", "攻略任意迷宮3次。"), 0),
            ]),
            ["exd/DeepDungeon.exh"] = singleColExh,
            ["exd/DeepDungeon_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (1u, NativeTestData.BuildPayload(4, [0], "死者宮殿"), 0),
            ]),
            ["exd/PlaceName.exh"] = singleColExh,
            ["exd/PlaceName_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (28u, NativeTestData.BuildPayload(4, [0], "利姆薩·羅敏薩下層甲板"), 0),
            ]),
        };

        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var rawSheets = NativeSurfaceLookup.ReadRawActionSheets(source);

        var dutyLookup = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: rawSheets,
            englishConditions:
            [
                (4u, "Sastasha", "Sastasha Short"),
                (292u, "The Bowl of Embers (Hard)", "Ifrit"),
            ],
            englishConditionDescs:
            [
                (4u, "A sea cave off the coast of Western La Noscea."),
            ],
            englishRoulettes:
            [
                (1u, "Duty Roulette: Leveling", "Duty Roulette", "Join a randomly selected leveling dungeon.", "Dungeons"),
            ],
            englishContentsNotes:
            [
                (10u, "Dungeon Master", "Complete 3 dungeons."),
            ],
            englishDeepDungeons:
            [
                (1u, "The Palace of the Dead"),
            ]);

        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishActions: [],
            englishTraits: [],
            englishCommands: [],
            englishStatuses: [],
            englishPlaces: [(28u, "PlaceName", "Limsa Lominsa Lower Decks")],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: rawSheets,
                DutyLookup: dutyLookup));

        return (surfaceLookup, dutyLookup);
    }

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)Math.Min(400, text.Length * 8), (ushort)20)));

    private void SetNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        _setTextCalls++;
        WriteRawNodeText(node, utf8NullTerminated);
    }

    private void ResizeNode(AtkTextNode* node)
    {
        _resizeCalls++;
        var buf = _nodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        var len = Math.Max(1, buf.Length - 1);
        var width = node->Width > 0 ? node->Width : (ushort)200;
        node->Height = (node->TextFlags & TextFlags.MultiLine) != 0
            ? (ushort)Math.Min(56, Math.Max(20, (len / 24 + 1) * 16))
            : (ushort)20;
        node->Width = width;
    }

    private void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        var buf = _nodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        width = (ushort)Math.Min(220, Math.Max(16, (buf.Length - 1) * 6));
        height = 20;
    }

    private AtkTextNode* AllocTextNode(
        string initialText,
        ushort width,
        ushort height,
        byte fontSize = 12,
        byte lineSpacing = 14,
        TextFlags flags = TextFlags.None)
    {
        var node = Alloc<AtkTextNode>();
        node->AtkResNode.Type = NodeType.Text;
        node->AtkResNode.NodeFlags = NodeFlags.Visible;
        node->Width = width;
        node->Height = height;
        node->FontSize = fontSize;
        node->LineSpacing = lineSpacing;
        node->TextFlags = flags;
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(initialText));
        return node;
    }

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        var copy = new byte[utf8NullTerminated.Length];
        Buffer.BlockCopy(utf8NullTerminated, 0, copy, 0, utf8NullTerminated.Length);
        var ptr = (byte*)NativeMemory.Alloc((nuint)copy.Length);
        _allocations.Add((nint)ptr);
        Marshal.Copy(copy, 0, (nint)ptr, copy.Length);

        node->NodeText.StringPtr = ptr;
        node->NodeText.BufSize = copy.Length;
        node->NodeText.BufUsed = copy.Length;
        node->NodeText.StringLength = copy.Length - 1;
        node->NodeText.IsEmpty = copy.Length <= 1;
        _nodeBuffers[(nint)node] = copy;
    }

    private static string ReadNodeText(AtkTextNode* node)
        => Encoding.UTF8.GetString(node->NodeText.AsSpan());

    private T* Alloc<T>() where T : unmanaged
    {
        var ptr = (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));
        _allocations.Add((nint)ptr);
        return ptr;
    }
}

[Collection("NativeUiRuntime")]
public sealed class DutyHandlerGatingTests : IDisposable
{
    private readonly bool _wasServing = NativeUiRuntime.Serving;

    public void Dispose()
    {
        NativeUiRuntime.Serving = _wasServing;
        NativeUiRuntime.SetServed(null);
    }

    [Fact]
    public void SurfaceGating_GatesDutiesAndDutyDescriptionsIndependently_AndYieldsWhenNativePageClaims()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.DutySettings.Mode = DisplayMode.InGameText;
        config.DutyDescriptionSettings.Mode = DisplayMode.Off;

        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(DutyTextPolicy.IsDutyNameInGameText(config));
        Assert.False(DutyTextPolicy.IsDutyDescriptionInGameText(config));
        Assert.True(DutyTextPolicy.IsAnyDutyInGameText(config));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.LookingForGroupDetailAddon));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsFinderConfirmAddon));

        // Duties owned by NativePage (claimed), DutyDescriptions stays InGameText.
        // Party Finder and Duty Pop addons stay idle when Duties is not in InGameText!
        config.DutySettings.Mode = DisplayMode.NativePage;
        config.DutyDescriptionSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Duties]);
        Assert.False(DutyTextPolicy.IsDutyNameInGameText(config));
        Assert.True(DutyTextPolicy.IsDutyDescriptionInGameText(config));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsFinderAddon));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsInfoAddon));
        Assert.False(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsFinderConfirmAddon));
        Assert.False(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.LookingForGroupAddon));
        Assert.False(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.LookingForGroupDetailAddon));

        // DutyDescriptions owned by NativePage (claimed), Duties stays InGameText.
        config.DutySettings.Mode = DisplayMode.InGameText;
        config.DutyDescriptionSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.SetServed([NativeComponent.DutyDescriptions]);
        Assert.True(DutyTextPolicy.IsDutyNameInGameText(config));
        Assert.False(DutyTextPolicy.IsDutyDescriptionInGameText(config));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.LookingForGroupDetailAddon));

        // Global PageAllSheets while serving claims both components -> both yield.
        config.PageAllSheets = true;
        NativeUiRuntime.SetServed([NativeComponent.Duties, NativeComponent.DutyDescriptions]);
        Assert.False(DutyTextPolicy.IsDutyNameInGameText(config));
        Assert.False(DutyTextPolicy.IsDutyDescriptionInGameText(config));
        Assert.False(DutyTextPolicy.IsAnyDutyInGameText(config));

        // Master switch off disables both.
        config.PageAllSheets = false;
        config.DutySettings.Mode = DisplayMode.InGameText;
        config.DutyDescriptionSettings.Mode = DisplayMode.InGameText;
        config.Enabled = false;
        Assert.False(DutyTextPolicy.IsAnyDutyInGameText(config));
    }
}
