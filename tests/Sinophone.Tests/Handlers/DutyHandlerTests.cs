using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text;
using Lumina.Text.Payloads;
using Serilog.Events;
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
    private readonly AtkNodeFixture _atk = new();
    private int _setTextCalls;
    private int _resizeCalls;

    public void Dispose()
    {
        _atk.Dispose();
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
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.RaidFinderAddon));
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.JournalDetailAddon));
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.ContentsFinderConfirmAddon));
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.ContentsFinderStatusAddon));
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.ContentsInfoAddon));
        Assert.False(DutyTextPolicy.RequiresPostDrawRestore(DutyTextPolicy.ContentsNoteAddon));
    }

    [Fact]
    public void RaidFinder_AllocatedAtkNodes_SwapsHighEndDutyNamesWithAffixesAndShowEnglishAndPreservesLayout()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var selectedNode = AllocTextNode("The Bowl of Embers (Hard)", width: 320, height: 22);
        var prefixedNode = AllocTextNode("iLv 650 Sastasha", width: 280, height: 22);
        var categoryNode = AllocTextNode("Duty Roulette", width: 180, height: 22);
        var unmatchedNode = AllocTextNode("Practice", width: 120, height: 22);

        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)selectedNode;
        selectedNode->AtkResNode.NextSiblingNode = (AtkResNode*)prefixedNode;
        prefixedNode->AtkResNode.NextSiblingNode = (AtkResNode*)categoryNode;
        categoryNode->AtkResNode.NextSiblingNode = (AtkResNode*)unmatchedNode;

        var selectedId = new ContentsId { ContentType = ContentsType.Regular, Id = 292u };
        Assert.True(DutyHandler.TranslateRaidFinderCore(
            swapper,
            addon,
            selectedId,
            dutyLookup,
            translateNames: true,
            showEnglish: true));

        Assert.Equal("伊弗利特殲滅戰 (The Bowl of Embers (Hard))", ReadNodeText(selectedNode));
        Assert.Equal("iLv 650 天然要害沙斯塔夏溶洞 (Sastasha)", ReadNodeText(prefixedNode));
        Assert.Equal("隨機任務", ReadNodeText(categoryNode));
        Assert.Equal("Practice", ReadNodeText(unmatchedNode));
        // Persistent list nodes keep PreserveLayout and never force TextFlags.Ellipsis.
        Assert.Equal(TextFlags.None, selectedNode->TextFlags & TextFlags.Ellipsis);
        Assert.Equal(TextFlags.None, prefixedNode->TextFlags & TextFlags.Ellipsis);

        // When translateNames is false, TranslateRaidFinderCore stays idle.
        swapper.ClearAddon(DutyTextPolicy.RaidFinderAddon, addon);
        Assert.False(DutyHandler.TranslateRaidFinderCore(
            swapper,
            addon,
            selectedId,
            dutyLookup,
            translateNames: false,
            showEnglish: false));
        Assert.Equal("The Bowl of Embers (Hard)", ReadNodeText(selectedNode));
    }

    [Fact]
    public void ContentsNote_AllocatedAtkNodes_SwapsChallengeTitlesAndDescriptionsIndependently()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var titleNode = AllocTextNode("Dungeon Master", width: 240, height: 22);
        var descNode = AllocTextNode("Complete 3 dungeons.", width: 320, height: 48,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var catNode = AllocTextNode("Dungeons", width: 160, height: 22);
        var rewardNode = AllocTextNode("10,000 Gil", width: 120, height: 22);

        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)titleNode;
        titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)descNode;
        descNode->AtkResNode.NextSiblingNode = (AtkResNode*)catNode;
        catNode->AtkResNode.NextSiblingNode = (AtkResNode*)rewardNode;

        // 1. Only Duties enabled -> translates challenge title & category, leaves description English.
        Assert.True(DutyHandler.TranslateContentsNoteCore(
            swapper,
            addon,
            dutyLookup,
            translateNames: true,
            translateDescriptions: false,
            showEnglish: true));
        Assert.Equal("迷宮挑戰", ReadNodeText(titleNode));
        Assert.Equal("Complete 3 dungeons.", ReadNodeText(descNode));
        Assert.Equal("迷宮挑戰", ReadNodeText(catNode));
        Assert.Equal("10,000 Gil", ReadNodeText(rewardNode));

        // 2. Only DutyDescriptions enabled -> translates challenge description, leaves title English.
        swapper.ClearAddon(DutyTextPolicy.ContentsNoteAddon, addon);
        Assert.True(DutyHandler.TranslateContentsNoteCore(
            swapper,
            addon,
            dutyLookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false));
        Assert.Equal("Dungeon Master", ReadNodeText(titleNode));
        Assert.Equal("攻略任意迷宮3次。", ReadNodeText(descNode));
        Assert.Equal((ushort)48, descNode->Height);

        // 3. Both enabled -> translates both titles and descriptions together.
        swapper.ClearAddon(DutyTextPolicy.ContentsNoteAddon, addon);
        Assert.True(DutyHandler.TranslateContentsNoteCore(
            swapper,
            addon,
            dutyLookup,
            translateNames: true,
            translateDescriptions: true,
            showEnglish: false));
        Assert.Equal("迷宮挑戰", ReadNodeText(titleNode));
        Assert.Equal("攻略任意迷宮3次。", ReadNodeText(descNode));
        Assert.Equal("10,000 Gil", ReadNodeText(rewardNode));
    }

    [Fact]
    public void ContentsFinderStatus_AllocatedAtkNodes_SwapsQueuedDutyAndRouletteTitlesWithAffixes()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var dutyNode = AllocTextNode("Sastasha", width: 280, height: 22);
        var rouletteNode = AllocTextNode("Duty Roulette: Leveling 04:12", width: 320, height: 22);
        var statusChrome = AllocTextNode("Average Wait Time: Less than 5m", width: 260, height: 22);

        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)dutyNode;
        dutyNode->AtkResNode.NextSiblingNode = (AtkResNode*)rouletteNode;
        rouletteNode->AtkResNode.NextSiblingNode = (AtkResNode*)statusChrome;

        var poppedDuty = new ContentsId { ContentType = ContentsType.Regular, Id = 4u };
        Assert.True(DutyHandler.TranslateContentsFinderStatusCore(
            swapper,
            addon,
            poppedDuty,
            queuedRouletteId: 1,
            dutyLookup,
            translateNames: true,
            showEnglish: true));

        Assert.Equal("天然要害沙斯塔夏溶洞 (Sastasha)", ReadNodeText(dutyNode));
        Assert.Equal("隨機任務：練級 (Duty Roulette: Leveling) 04:12", ReadNodeText(rouletteNode));
        Assert.Equal("Average Wait Time: Less than 5m", ReadNodeText(statusChrome));
        Assert.Equal(TextFlags.None, dutyNode->TextFlags & TextFlags.Ellipsis);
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

        // Plain AtkUnitBase* with ComponentType.List + ComponentType.RadioButton in UldManager.NodeList
        // (zero high-offset AddonLookingForGroup* casts).
        var addon = Alloc<AtkUnitBase>();
        var listCompNode = Alloc<AtkComponentNode>();
        listCompNode->AtkResNode.Type = (NodeType)1001;
        var list = Alloc<AtkComponentList>();
        var listInfo = Alloc<AtkUldComponentInfo>();
        listInfo->ComponentType = ComponentType.List;
        list->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)listInfo;
        list->AtkComponentBase.UldManager.ObjectCount = 1;

        var dutyRowNode = AllocTextNode("Sastasha", width: 200, height: 20);
        var playerCommentNode = AllocTextNode("Farm party, 2 chests, no salt", width: 240, height: 20);
        var multiLineCommentNode = AllocTextNode("Sastasha\nFast run", width: 240, height: 40);
        var seMultiLineCommentNode = AllocTextNode(string.Empty, width: 240, height: 40);
        WriteRawNodeText(seMultiLineCommentNode, [
            .. Encoding.UTF8.GetBytes("Sastasha"),
            0x02, 0x10, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Fast run"),
            0,
        ]);
        var leaderNode = AllocTextNode("Warrior Of Light", width: 160, height: 20);

        var renderer = Alloc<AtkComponentListItemRenderer>();
        renderer->ButtonTextNode = dutyRowNode;
        var rendererNodes = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(sizeof(AtkResNode*) * 4));
        _atk.Track((nint)rendererNodes);
        rendererNodes[0] = (AtkResNode*)playerCommentNode;
        rendererNodes[1] = (AtkResNode*)multiLineCommentNode;
        rendererNodes[2] = (AtkResNode*)seMultiLineCommentNode;
        rendererNodes[3] = (AtkResNode*)leaderNode;
        renderer->AtkComponentButton.AtkComponentBase.UldManager.NodeList = rendererNodes;
        renderer->AtkComponentButton.AtkComponentBase.UldManager.NodeListCount = 4;

        var rendererList = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentList.ListItem));
        _atk.Track((nint)rendererList);
        rendererList[0].AtkComponentListItemRenderer = renderer;
        list->ItemRendererList = rendererList;
        list->ListLength = 1;
        list->AllocatedItemRendererListLength = 1;
        listCompNode->Component = &list->AtkComponentBase;

        var catBtnNode = Alloc<AtkComponentNode>();
        catBtnNode->AtkResNode.Type = (NodeType)1002;
        var catBtn = Alloc<AtkComponentRadioButton>();
        var catInfo = Alloc<AtkUldComponentInfo>();
        catInfo->ComponentType = ComponentType.RadioButton;
        catBtn->AtkComponentButton.AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)catInfo;
        catBtn->AtkComponentButton.AtkComponentBase.UldManager.ObjectCount = 1;
        var catText = AllocTextNode("Dungeons", width: 120, height: 20);
        catBtn->AtkComponentButton.ButtonTextNode = catText;
        catBtnNode->Component = &catBtn->AtkComponentButton.AtkComponentBase;

        var uldNodes = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(sizeof(AtkResNode*) * 2));
        _atk.Track((nint)uldNodes);
        uldNodes[0] = (AtkResNode*)listCompNode;
        uldNodes[1] = (AtkResNode*)catBtnNode;
        addon->UldManager.NodeList = uldNodes;
        addon->UldManager.NodeListCount = 2;

        var swapped = DutyHandler.TranslateLookingForGroupCore(
            swapper,
            addon,
            liveNodes,
            dutyLookup,
            translateNames: true,
            showEnglish: false);

        Assert.True(swapped);
        Assert.Equal("天然要害沙斯塔夏溶洞", ReadNodeText(dutyRowNode));
        Assert.Equal("迷宮挑戰", ReadNodeText(catText));
        // Player comments (single-line, raw \n multi-line, and SeString 02 10 01 03 multi-line) and leader names are untouched.
        Assert.Equal("Farm party, 2 chests, no salt", ReadNodeText(playerCommentNode));
        Assert.Equal("Sastasha\nFast run", ReadNodeText(multiLineCommentNode));
        Assert.Equal("Sastasha\nFast run", SeStringNodeText.ReadNodePlainText(seMultiLineCommentNode));
        Assert.Equal("Warrior Of Light", ReadNodeText(leaderNode));

        // PostDraw restores exact English bytes.
        swapper.RestoreAfterDraw(DutyTextPolicy.LookingForGroupAddon, addon);
        Assert.Equal("Sastasha", ReadNodeText(dutyRowNode));
        Assert.Equal("Dungeons", ReadNodeText(catText));

        // Next PreDraw re-applies Chinese cleanly.
        Assert.False(swapper.ApplyForDraw(DutyTextPolicy.LookingForGroupAddon, addon));
        Assert.Equal("天然要害沙斯塔夏溶洞", ReadNodeText(dutyRowNode));
        Assert.Equal("迷宮挑戰", ReadNodeText(catText));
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

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var dutyNode = AllocTextNode("Sastasha", width: 360, height: 22);
        var rouletteNode = AllocTextNode("Duty Roulette: Leveling", width: 360, height: 22);
        var statusNode = AllocTextNode("Awaiting other players...", width: 200, height: 20);

        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)dutyNode;
        dutyNode->AtkResNode.NextSiblingNode = (AtkResNode*)rouletteNode;
        rouletteNode->AtkResNode.NextSiblingNode = (AtkResNode*)statusNode;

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
        // Persistent ContentsFinderConfirm never forces Ellipsis/OverflowHidden onto title nodes.
        Assert.Equal(0, (int)(dutyNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));

        // Steady-state SyncForDraw keeps Chinese with zero extra SetText calls.
        var setTextCountBeforeSync = _setTextCalls;
        Assert.False(swapper.SyncForDraw(DutyTextPolicy.ContentsFinderConfirmAddon, addon));
        Assert.Equal(setTextCountBeforeSync, _setTextCalls);
    }

    [Fact]
    public void ContentsFinder_AllocatedAtkNodes_ResolvesListNamesAndDynamicSelectedDescriptionIndependently()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var listRowNode = AllocTextNode("Lv. 15 Sastasha", width: 360, height: 20);
        var rouletteRowNode = AllocTextNode("Duty Roulette: Leveling", width: 360, height: 20);
        var descNode = AllocTextNode("A sea cave off the coast of Western La Noscea.", width: 280, height: 60,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var unrelatedNode = AllocTextNode("0/5 Selected", width: 120, height: 20);

        addon->RootNode = root;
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
        swapper.ClearAddon(DutyTextPolicy.ContentsFinderAddon, addon);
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
        // Persistent ContentsFinder rows keep PreserveLayout (never forcing Ellipsis|OverflowHidden).
        Assert.Equal(0, (int)(listRowNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));
        Assert.Equal(0, (int)(rouletteRowNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));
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
        Assert.Equal(0, (int)(noteTitle->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));
        Assert.Equal(0, (int)(potdNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));
    }

    [Fact]
    public void ResolveFallbackSelectedDuty_UsesRouletteOnTabZeroAndRegularOtherwise()
    {
        var existing = new ContentsId { ContentType = ContentsType.Regular, Id = 42u };
        Assert.Equal(existing, DutyTextPolicy.ResolveFallbackSelectedDuty(existing, interfaceSubSelectedDutyId: 1, selectedTab: 0));

        var rouletteFallback = DutyTextPolicy.ResolveFallbackSelectedDuty(default, interfaceSubSelectedDutyId: 3, selectedTab: 0);
        Assert.Equal(ContentsType.Roulette, rouletteFallback.ContentType);
        Assert.Equal(3u, rouletteFallback.Id);

        var regularFallback = DutyTextPolicy.ResolveFallbackSelectedDuty(default, interfaceSubSelectedDutyId: 292, selectedTab: 1);
        Assert.Equal(ContentsType.Regular, regularFallback.ContentType);
        Assert.Equal(292u, regularFallback.Id);

        Assert.Equal(default, DutyTextPolicy.ResolveFallbackSelectedDuty(default, interfaceSubSelectedDutyId: 0, selectedTab: 0));
    }

    [Fact]
    public void ContentsFinderAndContentsInfo_DecodeSeStringReEncodeNewLinesAndRejectStaleSelectedDuty()
    {
        var cfcExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 1000)], 1);
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 1000)], 1);
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        byte[] nl = [0x02, 0x10, 0x01, 0x03];

        byte[] cnIfritDesc =
        [
            .. Encoding.UTF8.GetBytes("炎神伊弗利特降臨。"),
            .. nl,
            .. Encoding.UTF8.GetBytes("擊敗蠻神！"),
        ];
        byte[] cnNoteDesc =
        [
            .. Encoding.UTF8.GetBytes("攻略迷宮3次。"),
            .. nl,
            .. Encoding.UTF8.GetBytes("每週重置。"),
        ];

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ContentFinderCondition.exh"] = cfcExh,
            ["exd/ContentFinderCondition_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (4u, NativeTestData.BuildPayload(12, [0, 4, 8], "d1d1", "天然要害沙斯塔夏溶洞", "沙斯塔夏"), 0),
                (292u, NativeTestData.BuildPayload(12, [0, 4, 8], "t1b1", "托托-拉克千獄", "千獄"), 0),
            ]),
            ["exd/ContentFinderConditionTransient.exh"] = singleColExh,
            ["exd/ContentFinderConditionTransient_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (4u, NativeTestData.BuildPayload(4, [0], "位於西拉諾西亞海岸的海蝕洞穴。"), 0),
                (292u, BuildSingleColRawPayload(cnIfritDesc), 0),
            ]),
            ["exd/ContentsNote.exh"] = twoColExh,
            ["exd/ContentsNote_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (10u, BuildTwoColRawPayload(Encoding.UTF8.GetBytes("迷宮挑戰"), cnNoteDesc), 0),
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
                (4u, "Sastasha", "Sastasha"),
                (292u, "The Thousand Maws of Toto-Rak", "Toto-Rak"),
            ],
            englishConditionDescs:
            [
                (4u, "A sea cave off the coast of Western La Noscea."),
                (292u, "Ifrit rises in flame.\nDefeat the primal!"),
            ],
            englishContentsNotes:
            [
                (10u, "Dungeon Master", "Complete 3 dungeons.\nResets weekly."),
            ]);

        var swapper = CreateSwapper();
        var cfAddon = Alloc<AtkUnitBase>();
        var cfRoot = Alloc<AtkResNode>();
        // Binary SeString Hyphen + NonBreakingSpace in duty name node.
        var nameNode = AllocTextNode(string.Empty, width: 320, height: 22);
        WriteRawNodeText(nameNode, [
            .. Encoding.UTF8.GetBytes("The Thousand Maws of"),
            0x02, 0x1D, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Toto"),
            0x02, 0x1F, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Rak"),
            0,
        ]);
        // Binary SeString NewLine in description node.
        var descNode = AllocTextNode(string.Empty, width: 320, height: 80, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        WriteRawNodeText(descNode, [
            .. Encoding.UTF8.GetBytes("Ifrit rises in flame."),
            .. nl,
            .. Encoding.UTF8.GetBytes("Defeat the primal!"),
            0,
        ]);
        cfAddon->RootNode = cfRoot;
        cfRoot->ChildNode = (AtkResNode*)nameNode;
        nameNode->AtkResNode.NextSiblingNode = (AtkResNode*)descNode;

        // Pass STALE selectedDuty (Id = 4 Sastasha) while displayed description is Duty 292!
        var staleSelected = new ContentsId { ContentType = ContentsType.Regular, Id = 4u };
        Assert.True(DutyHandler.TranslateContentsFinderCore(
            swapper,
            cfAddon,
            staleSelected,
            selectedEnglishDescription: "Ifrit rises in flame.\nDefeat the primal!",
            contentListIdsByEnglish: null,
            dutyLookup,
            translateNames: true,
            translateDescriptions: true,
            showEnglish: false));

        Assert.Equal("托托-拉克千獄", ReadNodeText(nameNode));
        // Must pick Duty 292's Chinese description (NOT stale Sastasha's!) and re-encode 02 10 01 03!
        Assert.True(descNode->NodeText.AsSpan().SequenceEqual(cnIfritDesc));

        // ContentsInfo binary SeString description also decodes and re-encodes 02 10 01 03.
        var infoAddon = Alloc<AtkUnitBase>();
        var infoRoot = Alloc<AtkResNode>();
        var infoDesc = AllocTextNode(string.Empty, width: 320, height: 80, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        WriteRawNodeText(infoDesc, [
            .. Encoding.UTF8.GetBytes("Complete 3 dungeons."),
            .. nl,
            .. Encoding.UTF8.GetBytes("Resets weekly."),
            0,
        ]);
        infoAddon->RootNode = infoRoot;
        infoRoot->ChildNode = (AtkResNode*)infoDesc;

        Assert.True(DutyHandler.TranslateContentsInfoCore(
            swapper,
            infoAddon,
            dutyLookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false));
        Assert.True(infoDesc->NodeText.AsSpan().SequenceEqual(cnNoteDesc));
    }

    [Fact]
    public void ContentsFinderAndLookingForGroup_SignaturesAndRendererBoundsGuard_DetectChangesSafely()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        // ContentsFinder TreeList with AllocatedItemRendererListLength > 0 plus an unallocated second list.
        var cf = Alloc<AtkUnitBase>();
        var treeNode = Alloc<AtkComponentNode>();
        treeNode->AtkResNode.Type = (NodeType)1001;
        var treeList = Alloc<AtkComponentTreeList>();
        var treeInfo = Alloc<AtkUldComponentInfo>();
        treeInfo->ComponentType = ComponentType.TreeList;
        treeList->AtkComponentList.AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)treeInfo;
        treeList->AtkComponentList.AtkComponentBase.UldManager.ObjectCount = 1;
        var renderer = Alloc<AtkComponentListItemRenderer>();
        var rowText = AllocTextNode("Sastasha", width: 240, height: 20);
        renderer->ButtonTextNode = rowText;
        var items = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentList.ListItem));
        _atk.Track((nint)items);
        items[0].AtkComponentListItemRenderer = renderer;
        treeList->AtkComponentList.ItemRendererList = items;
        treeList->AtkComponentList.ListLength = 1;
        treeList->AtkComponentList.AllocatedItemRendererListLength = 1;
        treeList->ItemCount = 1;
        treeNode->Component = &treeList->AtkComponentList.AtkComponentBase;

        var badListNode = Alloc<AtkComponentNode>();
        badListNode->AtkResNode.Type = (NodeType)1002;
        var badList = Alloc<AtkComponentList>();
        var badInfo = Alloc<AtkUldComponentInfo>();
        badInfo->ComponentType = ComponentType.List;
        badList->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)badInfo;
        badList->AtkComponentBase.UldManager.ObjectCount = 1;
        badList->ItemRendererList = (AtkComponentList.ListItem*)0x1000; // must NOT be dereferenced when Allocated == 0!
        badList->ListLength = 8;
        badList->AllocatedItemRendererListLength = 0;
        badListNode->Component = &badList->AtkComponentBase;

        var pageText = AllocTextNode("1/3", width: 60, height: 20);
        var cfUld = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(sizeof(AtkResNode*) * 3));
        _atk.Track((nint)cfUld);
        cfUld[0] = (AtkResNode*)treeNode;
        cfUld[1] = (AtkResNode*)badListNode;
        cfUld[2] = (AtkResNode*)pageText;
        cf->UldManager.NodeList = cfUld;
        cf->UldManager.NodeListCount = 3;

        // LFG signature detects page flip even when ListLength/ScrollOffset are unchanged.
        var lfgSig1 = DutyHandler.ComputeLfgAddonSignature(cf);
        WriteRawNodeText(pageText, DrawNodeSwapper.ToNullTerminatedUtf8("2/3"));
        var lfgSig2 = DutyHandler.ComputeLfgAddonSignature(cf);
        Assert.NotEqual(lfgSig1, lfgSig2);

        // TranslateContentsFinderCore discovers the TreeList renderer row and skips badList safely.
        Assert.True(DutyHandler.TranslateContentsFinderCore(
            swapper,
            cf,
            default,
            selectedEnglishDescription: null,
            contentListIdsByEnglish: null,
            dutyLookup,
            translateNames: true,
            translateDescriptions: false,
            showEnglish: false));
        Assert.Equal("天然要害沙斯塔夏溶洞", ReadNodeText(rowText));

        // LookingForGroupDetail signature detects late-populated DutyNameTextNode with unchanged listingId/dutyId.
        var detail = Alloc<AddonLookingForGroupDetail>();
        var dutyTitle = AllocTextNode(string.Empty, width: 240, height: 22);
        detail->DutyNameTextNode = dutyTitle;
        var detailSig1 = DutyHandler.ComputeLfgDetailSignature(listingId: 99, dutyId: 292, detail);
        WriteRawNodeText(dutyTitle, DrawNodeSwapper.ToNullTerminatedUtf8("The Bowl of Embers (Hard)"));
        var detailSig2 = DutyHandler.ComputeLfgDetailSignature(listingId: 99, dutyId: 292, detail);
        Assert.NotEqual(detailSig1, detailSig2);
    }

    [Fact]
    public void RefreshCore_ClearsAndMarksDirtyWithoutSynchronousTranslation()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();
        var addon = Alloc<AtkUnitBase>();
        addon->VisibilityFlags = 1;
        var root = Alloc<AtkResNode>();
        var titleNode = AllocTextNode("Sastasha", width: 200, height: 22);
        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)titleNode;

        Assert.True(DutyHandler.TranslateContentsFinderCore(
            swapper,
            addon,
            selectedDuty: default,
            selectedEnglishDescription: null,
            contentListIdsByEnglish: null,
            dutyLookup,
            translateNames: true,
            translateDescriptions: false,
            showEnglish: false));
        swapper.MarkScanned(DutyTextPolicy.ContentsFinderAddon, clearDirty: true);
        Assert.Equal("天然要害沙斯塔夏溶洞", ReadNodeText(titleNode));
        Assert.False(swapper.IsDirty(DutyTextPolicy.ContentsFinderAddon));

        var config = new Configuration { Enabled = true };
        config.DutySettings.Mode = DisplayMode.InGameText;
        config.DutyDescriptionSettings.Mode = DisplayMode.InGameText;

        var setTextBeforeRefresh = _setTextCalls;
        DutyHandler.RefreshCore(
            swapper,
            config,
            name => string.Equals(name, DutyTextPolicy.ContentsFinderAddon, StringComparison.Ordinal) ? (nint)addon : 0);

        // RefreshCore restores the existing swap to English (1 SetText) and marks enabled addons
        // dirty for the next PreDraw — NEVER synchronously re-translating to Chinese!
        Assert.Equal("Sastasha", ReadNodeText(titleNode));
        Assert.Equal(setTextBeforeRefresh + 1, _setTextCalls);
        Assert.True(swapper.IsDirty(DutyTextPolicy.ContentsFinderAddon));
        Assert.True(swapper.IsDirty(DutyTextPolicy.LookingForGroupAddon));
        Assert.False(swapper.HasEntries(DutyTextPolicy.ContentsFinderAddon));
    }

    [Fact]
    public void ContentsFinder_MissingRouletteId_NeverCrossResolvesToDutyConditionId()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        // Roulette row ID 4 does NOT exist in ContentRoulette, while ContentFinderCondition row 4
        // IS Sastasha ("天然要害沙斯塔夏溶洞"). Must NEVER cross-resolve to Sastasha!
        var newRouletteNode = AllocTextNode("Duty Roulette: Future Patch", width: 260, height: 22);
        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)newRouletteNode;

        var listIds = new Dictionary<string, ContentsId>(StringComparer.OrdinalIgnoreCase)
        {
            ["Duty Roulette: Future Patch"] = new ContentsId { ContentType = ContentsType.Roulette, Id = 4u },
        };

        Assert.False(DutyHandler.TranslateContentsFinderCore(
            swapper,
            addon,
            selectedDuty: default,
            selectedEnglishDescription: null,
            contentListIdsByEnglish: listIds,
            dutyLookup,
            translateNames: true,
            translateDescriptions: false,
            showEnglish: false));
        Assert.Equal("Duty Roulette: Future Patch", ReadNodeText(newRouletteNode));
    }

    [Fact]
    public void MatchesSelectedDescription_AndContentsFinder_MatchSoftHyphenWrappedDescriptions()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        Assert.True(DutyTextPolicy.MatchesSelectedDescription(
            "A sea cave off the coast of Wes-\rtern La Noscea.",
            "A sea cave off the coast of Western La Noscea."));

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var descNode = AllocTextNode(
            "A sea cave off the coast of Wes-\rtern La Noscea.",
            width: 300,
            height: 60,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)descNode;

        Assert.True(DutyHandler.TranslateContentsFinderCore(
            swapper,
            addon,
            selectedDuty: new ContentsId { ContentType = ContentsType.Regular, Id = 4u },
            selectedEnglishDescription: "A sea cave off the coast of Western La Noscea.",
            contentListIdsByEnglish: null,
            dutyLookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false));
        Assert.Equal("位於西拉諾西亞海岸的海蝕洞穴。", ReadNodeText(descNode));
    }

    [Fact]
    public void WrappedDutyTitles_MatchIdFirstAndNeverLeakCarriageReturnIntoBilingualSuffix()
    {
        var (surfaceLookup, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        // 1. ContentsFinderConfirm multi-line wrapped title with ID-first match + ShowEnglish.
        var confirmAddon = Alloc<AtkUnitBase>();
        var confirmRoot = Alloc<AtkResNode>();
        var confirmTitle = AllocTextNode(
            "The Bowl of\rEm-\rbers (Hard)",
            width: 240,
            height: 44,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        confirmAddon->RootNode = confirmRoot;
        confirmRoot->ChildNode = (AtkResNode*)confirmTitle;

        Assert.True(DutyHandler.TranslateContentsFinderConfirmCore(
            swapper,
            confirmAddon,
            poppedDuty: new ContentsId { ContentType = ContentsType.Regular, Id = 292u },
            queuedRouletteId: 0,
            dutyLookup,
            translateNames: true,
            showEnglish: true));
        Assert.Equal("伊弗利特殲滅戰 (The Bowl of Embers (Hard))", ReadNodeText(confirmTitle));
        Assert.DoesNotContain('\r', ReadNodeText(confirmTitle));

        // 2. LookingForGroupDetail wrapped title with ID-first match + ShowEnglish.
        var detailAddon = Alloc<AddonLookingForGroupDetail>();
        var detailRoot = Alloc<AtkResNode>();
        var detailTitle = AllocTextNode("The Bowl of\rEmbers (Hard)", width: 320, height: 22);
        detailAddon->AtkUnitBase.RootNode = detailRoot;
        detailRoot->ChildNode = (AtkResNode*)detailTitle;
        detailAddon->DutyNameTextNode = detailTitle;

        Assert.True(DutyHandler.TranslateLookingForGroupDetailCore(
            swapper,
            detailAddon,
            lastViewedDutyId: 292u,
            dutyLookup,
            surfaceLookup,
            translateNames: true,
            showEnglish: true,
            translateLocationPlace: false,
            mapShowEnglish: false));
        Assert.Equal("伊弗利特殲滅戰 (The Bowl of Embers (Hard))", ReadNodeText(detailTitle));
        Assert.DoesNotContain('\r', ReadNodeText(detailTitle));

        // 3. Real intra-word hyphen wrapped at its hyphen ("Heaven-\ron-High" DeepDungeon) MUST
        // keep the real hyphen in ShowEnglish ("天之御柱 (Heaven-on-High)"), while a soft-hyphen
        // wrapped title ("Extraor-\rdinary Dungeon") still strips the soft hyphen!
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);
        var ddFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/DeepDungeon.exh"] = singleColExh,
            ["exd/DeepDungeon_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2u, NativeTestData.BuildPayload(4, [0], "天之御柱"), 0),
                (3u, NativeTestData.BuildPayload(4, [0], "非凡深層迷宮"), 0),
            ]),
        };
        using var ddSource = new NativeRawPageSource(p => ddFiles.GetValueOrDefault(p), "tc");
        var ddLookup = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(ddSource),
            englishDeepDungeons:
            [
                (2u, "Heaven-on-High"),
                (3u, "Extraordinary Dungeon"),
            ]);

        var infoAddon = Alloc<AtkUnitBase>();
        var infoRoot = Alloc<AtkResNode>();
        var hohNode = AllocTextNode("Heaven-\ron-High", width: 260, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var softDdNode = AllocTextNode("Extraor-\rdinary Dungeon", width: 260, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        infoAddon->RootNode = infoRoot;
        infoRoot->ChildNode = (AtkResNode*)hohNode;
        hohNode->AtkResNode.NextSiblingNode = (AtkResNode*)softDdNode;

        Assert.True(DutyHandler.TranslateContentsInfoCore(
            swapper,
            infoAddon,
            ddLookup,
            translateNames: true,
            translateDescriptions: false,
            showEnglish: true));
        Assert.Equal("天之御柱 (Heaven-on-High)", ReadNodeText(hohNode));
        Assert.Equal("非凡深層迷宮 (Extraordinary Dungeon)", ReadNodeText(softDdNode));
    }

    [Fact]
    public void LookingForGroup_SkipsMultiLineCommentNodesAndAffixWrappedCommentsMatchingDutyNames()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();
        var liveNodes = new HashSet<nint>();

        var addon = Alloc<AtkUnitBase>();
        var listCompNode = Alloc<AtkComponentNode>();
        listCompNode->AtkResNode.Type = (NodeType)1001;
        var list = Alloc<AtkComponentList>();
        var listInfo = Alloc<AtkUldComponentInfo>();
        listInfo->ComponentType = ComponentType.List;
        list->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)listInfo;
        list->AtkComponentBase.UldManager.ObjectCount = 1;

        var dutyTitleNode = AllocTextNode("Sastasha", width: 200, height: 20);
        // Single-line text inside a MultiLine PF comment node matching an exact duty name MUST stay untouched!
        var multiLineCommentNode = AllocTextNode("Sastasha", width: 240, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        // Affix-decorated player comment matching a duty name after stripping bullets/counters MUST stay untouched!
        var decoratedCommentNode = AllocTextNode("• Sastasha 0/4", width: 240, height: 20);

        var renderer = Alloc<AtkComponentListItemRenderer>();
        renderer->ButtonTextNode = dutyTitleNode;
        var rendererNodes = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(sizeof(AtkResNode*) * 2));
        _atk.Track((nint)rendererNodes);
        rendererNodes[0] = (AtkResNode*)multiLineCommentNode;
        rendererNodes[1] = (AtkResNode*)decoratedCommentNode;
        renderer->AtkComponentButton.AtkComponentBase.UldManager.NodeList = rendererNodes;
        renderer->AtkComponentButton.AtkComponentBase.UldManager.NodeListCount = 2;

        var rendererList = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentList.ListItem));
        _atk.Track((nint)rendererList);
        rendererList[0].AtkComponentListItemRenderer = renderer;
        list->ItemRendererList = rendererList;
        list->ListLength = 1;
        list->AllocatedItemRendererListLength = 1;
        listCompNode->Component = &list->AtkComponentBase;

        var uldNodes = (AtkResNode**)NativeMemory.AllocZeroed((nuint)sizeof(AtkResNode*));
        _atk.Track((nint)uldNodes);
        uldNodes[0] = (AtkResNode*)listCompNode;
        addon->UldManager.NodeList = uldNodes;
        addon->UldManager.NodeListCount = 1;

        Assert.True(DutyHandler.TranslateLookingForGroupCore(
            swapper,
            addon,
            liveNodes,
            dutyLookup,
            translateNames: true,
            showEnglish: false));

        Assert.Equal("天然要害沙斯塔夏溶洞", ReadNodeText(dutyTitleNode));
        Assert.Equal("Sastasha", ReadNodeText(multiLineCommentNode));
        Assert.Equal("• Sastasha 0/4", ReadNodeText(decoratedCommentNode));
    }

    [Fact]
    public void ContentsFinderAndContentsInfo_ReturnFalseAndLogOnceWhenDescriptionWrapOverflows()
    {
        var (_, dutyLookup) = CreateSampleLookups();
        var overflowingSwapper = new DrawNodeSwapper(new DrawNodeOperations(
            (node, utf8) => WriteRawNodeText(node, utf8),
            node =>
            {
                // Always overflow maxWrapExtraHeight = 0 during WrapMultiLine fit attempts.
                node->Height = 500;
            },
            (AtkTextNode* node, out ushort w, out ushort h) =>
            {
                w = node->Width;
                h = 20;
            },
            static (_, text) => ((ushort)Math.Min(400, Math.Max(16, text.Length * 8)), 20)));

        var fakeLog = new FakePluginLog();
        var config = new Configuration { LogPlugin = true };
        var pluginLog = new PluginLog(fakeLog, config, LogCategory.Plugin);

        var cfAddon = Alloc<AtkUnitBase>();
        var cfRoot = Alloc<AtkResNode>();
        var desc1 = AllocTextNode(
            "A sea cave off the coast of Western La Noscea.",
            width: 240,
            height: 20,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var desc2 = AllocTextNode(
            "A sea cave off the coast of Western La Noscea.",
            width: 240,
            height: 20,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        cfAddon->RootNode = cfRoot;
        cfRoot->ChildNode = (AtkResNode*)desc1;
        desc1->AtkResNode.NextSiblingNode = (AtkResNode*)desc2;

        // Both description swaps overflow -> TranslateContentsFinderCore MUST return false and log once.
        Assert.False(DutyHandler.TranslateContentsFinderCore(
            overflowingSwapper,
            cfAddon,
            selectedDuty: new ContentsId { ContentType = ContentsType.Regular, Id = 4u },
            selectedEnglishDescription: "A sea cave off the coast of Western La Noscea.",
            contentListIdsByEnglish: null,
            dutyLookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false,
            pluginLog));

        Assert.Equal("A sea cave off the coast of Western La Noscea.", ReadNodeText(desc1));
        Assert.Equal(1, fakeLog.Entries.Count(e => e.Level == LogEventLevel.Debug && e.Message.Contains("Duty description swap did not fit", StringComparison.Ordinal)));

        // ContentsInfo also returns false and logs once when description overflows.
        var infoAddon = Alloc<AtkUnitBase>();
        var infoRoot = Alloc<AtkResNode>();
        var infoDesc = AllocTextNode(
            "Complete 3 dungeons.",
            width: 200,
            height: 20,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        infoAddon->RootNode = infoRoot;
        infoRoot->ChildNode = (AtkResNode*)infoDesc;

        Assert.False(DutyHandler.TranslateContentsInfoCore(
            overflowingSwapper,
            infoAddon,
            dutyLookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false,
            pluginLog));

        Assert.Equal("Complete 3 dungeons.", ReadNodeText(infoDesc));
        Assert.Equal(2, fakeLog.Entries.Count(e => e.Level == LogEventLevel.Debug && e.Message.Contains("Duty description swap did not fit", StringComparison.Ordinal)));
    }

    [Fact]
    public void DutyJournalDetail_AllocatedAtkNodes_TranslatesTitleAndStubHeightCanvasDescriptionIndependently()
    {
        var (_, dutyLookup) = CreateSampleLookups();

        // Simulate live AtkComponentJournalCanvas stub ULD height (372x22) where MeasureNode reports
        // the real wrapped English height (140px) while Chinese wraps to 60px <= 140px.
        var canvasSwapper = new DrawNodeSwapper(new DrawNodeOperations(
            SetNodeText,
            node =>
            {
                _resizeCalls++;
                node->Height = (node->TextFlags & TextFlags.MultiLine) != 0 ? (ushort)60 : (ushort)22;
            },
            (AtkTextNode* node, out ushort w, out ushort h) =>
            {
                w = node->Width;
                h = (node->TextFlags & TextFlags.MultiLine) != 0 ? (ushort)140 : (ushort)22;
            },
            static (_, text) => ((ushort)Math.Min(400, text.Length * 8), (ushort)20)));

        var addon = Alloc<AddonJournalDetail>();
        var root = Alloc<AtkResNode>();
        var titleNode = AllocTextNode("Sastasha", width: 340, height: 50, fontSize: 18, lineSpacing: 20, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var canvas = Alloc<AtkComponentJournalCanvas>();
        var canvasRoot = Alloc<AtkResNode>();
        var descNode = AllocTextNode("A sea cave off the coast of Western La Noscea.", width: 372, height: 22, fontSize: 14, lineSpacing: 20, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var infoNode = AllocTextNode("Time Limit: 90 minutes", width: 368, height: 104, flags: TextFlags.MultiLine | TextFlags.WordWrap);

        var acceptButton = Alloc<AtkComponentButton>();
        var buttonText = AllocTextNode("Sastasha", width: 100, height: 20);
        acceptButton->ButtonTextNode = buttonText;

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)titleNode;
        titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)buttonText;
        addon->DutyNameTextNode = titleNode;
        addon->AcceptMapButton = acceptButton;

        canvas->AtkComponentBase.UldManager.RootNode = canvasRoot;
        canvasRoot->ChildNode = (AtkResNode*)descNode;
        descNode->AtkResNode.NextSiblingNode = (AtkResNode*)infoNode;
        addon->JournalCanvasNode = canvas;

        var selectedDuty = new ContentsId { ContentType = ContentsType.Regular, Id = 4u };

        // 1. DutyDescriptions ONLY: canvas description translates, title and button stay English,
        //    and stub height (22px) stays unchanged so sections below never shift or overlap.
        Assert.True(DutyHandler.TranslateDutyJournalDetailCore(
            canvasSwapper,
            addon,
            selectedDuty,
            selectedEnglishDescription: "A sea cave off the coast of Western La Noscea.",
            contentListIdsByEnglish: null,
            dutyLookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false));

        Assert.Equal("Sastasha", ReadNodeText(titleNode));
        Assert.Equal("位於西拉諾西亞海岸的海蝕洞穴。", ReadNodeText(descNode));
        Assert.Equal((ushort)22, descNode->Height);
        Assert.Equal((ushort)372, descNode->Width);
        Assert.Equal("Time Limit: 90 minutes", ReadNodeText(infoNode));
        Assert.Equal("Sastasha", ReadNodeText(buttonText));

        // 2. Clear restores exact original English text and dimensions.
        canvasSwapper.ClearAddon(DutyTextPolicy.JournalDetailAddon, &addon->AtkUnitBase);
        Assert.Equal("A sea cave off the coast of Western La Noscea.", ReadNodeText(descNode));
        Assert.Equal((ushort)22, descNode->Height);

        // 3. Both Duties (bilingual) and DutyDescriptions enabled: DutyNameTextNode keeps MultiLine
        //    (no Ellipsis forced) and canvas description translates cleanly.
        Assert.True(DutyHandler.TranslateDutyJournalDetailCore(
            canvasSwapper,
            addon,
            selectedDuty,
            selectedEnglishDescription: "A sea cave off the coast of Western La Noscea.",
            contentListIdsByEnglish: null,
            dutyLookup,
            translateNames: true,
            translateDescriptions: true,
            showEnglish: true));

        Assert.Equal("天然要害沙斯塔夏溶洞 (Sastasha)", ReadNodeText(titleNode));
        Assert.Equal(0, (int)(titleNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));
        Assert.Equal("位於西拉諾西亞海岸的海蝕洞穴。", ReadNodeText(descNode));
        Assert.Equal("Sastasha", ReadNodeText(buttonText));
    }

    [Fact]
    public void DutyJournalDetail_RouletteResetTime_GenderIfRows_AndPlainUtf8ToSeStringNewLines()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 1000)], 1);
        var rouletteExh = NativeTestData.BuildExh(20, [0, 4, 8, 12, 16], [(0, 100)], 1);
        byte[] nl = [0x02, 0x10, 0x01, 0x03];

        var cnRouletteDesc = new SeStringBuilder()
            .Append("随机参加当前可以参加的迷宫。")
            .BeginMacro(MacroCode.NewLine).EndMacro()
            .Append("※奖励获取权会在每日")
            .BeginMacro(MacroCode.SetResetTime).AppendUIntExpression(0).EndMacro()
            .BeginMacro(MacroCode.If).AppendUIntExpression(1).AppendStringExpression("1").AppendStringExpression("0").EndMacro()
            .Append("点刷新。")
            .GetViewAsSpan()
            .ToArray();

        byte[][] rCols =
        [
            Encoding.UTF8.GetBytes("随机任务：练级迷宫"),
            Encoding.UTF8.GetBytes("练级迷宫"),
            [],
            cnRouletteDesc,
            Encoding.UTF8.GetBytes("任务类型：迷宫"),
        ];
        var rOffsets = new uint[5];
        var rCursor = 0u;
        for (var i = 0; i < rCols.Length; i++)
        {
            rOffsets[i] = rCursor;
            rCursor += (uint)rCols[i].Length + 1;
        }
        var rPayload = new byte[20 + (int)rCursor];
        for (var i = 0; i < rOffsets.Length; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(rPayload.AsSpan(i * 4, 4), rOffsets[i]);
        var rWrite = 20;
        foreach (var col in rCols)
        {
            Buffer.BlockCopy(col, 0, rPayload, rWrite, col.Length);
            rWrite += col.Length + 1;
        }

        byte[] cnMultiParaDutyDesc =
        [
            .. Encoding.UTF8.GetBytes("第一段剧情说明。"),
            .. nl,
            .. Encoding.UTF8.GetBytes("第二段补充说明。"),
        ];

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ContentRoulette.exh"] = rouletteExh,
            ["exd/ContentRoulette_0_chs.exd"] = NativeTestData.BuildExd([(1u, rPayload, 0)]),
            ["exd/ContentFinderConditionTransient.exh"] = singleColExh,
            ["exd/ContentFinderConditionTransient_0_chs.exd"] = NativeTestData.BuildExd([(243u, BuildSingleColRawPayload(cnMultiParaDutyDesc), 0)]),
        };

        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "chs");
        var lookup = DutyLookup.Build(
            ChineseVariant.Simplified,
            ChineseConversion.None,
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source),
            englishRoulettes:
            [
                (1u, "Duty Roulette: Leveling", "Leveling", "A dungeon will be selected at random.\n※Reward eligibility resets at  (Earth time) each day.", "Dungeons"),
            ],
            englishConditionDescs:
            [
                (243u, "No single warrior could slay a primal on her own."),
                (243u, "No single warrior could slay a primal on his own."),
            ]);

        var swapper = CreateSwapper();
        var addon = Alloc<AddonJournalDetail>();
        var canvas = Alloc<AtkComponentJournalCanvas>();
        var canvasRoot = Alloc<AtkResNode>();
        // Plain UTF-8 English node (NO 0x02 SeString macros) for roulette with evaluated "11 p.m."
        const string liveRouletteEn = "A dungeon will be selected at random.\n※Reward eligibility resets at 11 p.m. (Earth time) each day.";
        var descNode = AllocTextNode(liveRouletteEn, width: 372, height: 80, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        canvas->AtkComponentBase.UldManager.RootNode = canvasRoot;
        canvasRoot->ChildNode = (AtkResNode*)descNode;
        addon->JournalCanvasNode = canvas;

        Assert.True(DutyHandler.TranslateDutyJournalDetailCore(
            swapper,
            addon,
            selectedDuty: new ContentsId { ContentType = ContentsType.Roulette, Id = 1u },
            selectedEnglishDescription: liveRouletteEn,
            contentListIdsByEnglish: null,
            lookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false));

        byte[] expectedRouletteBytes =
        [
            .. Encoding.UTF8.GetBytes("随机参加当前可以参加的迷宫。"),
            .. nl,
            .. Encoding.UTF8.GetBytes("※奖励获取权会在每日23点刷新。"),
        ];
        Assert.True(descNode->NodeText.AsSpan().SequenceEqual(expectedRouletteBytes));

        // Now switch to Row 243 ("on his own") with single-paragraph plain UTF-8 English and
        // multi-paragraph Chinese -> must STILL encode 02 10 01 03 NewLine macros!
        swapper.ClearAddon(DutyTextPolicy.JournalDetailAddon, &addon->AtkUnitBase);
        WriteRawNodeText(descNode, DrawNodeSwapper.ToNullTerminatedUtf8("No single warrior could slay a primal on his own."));

        Assert.True(DutyHandler.TranslateDutyJournalDetailCore(
            swapper,
            addon,
            selectedDuty: new ContentsId { ContentType = ContentsType.Regular, Id = 243u },
            selectedEnglishDescription: "No single warrior could slay a primal on his own.",
            contentListIdsByEnglish: null,
            lookup,
            translateNames: false,
            translateDescriptions: true,
            showEnglish: false));

        Assert.True(descNode->NodeText.AsSpan().SequenceEqual(cnMultiParaDutyDesc));

        // Signature detects duty, owner, description bytes, and DutyNameTextNode changes.
        var titleNode = AllocTextNode("The Pool of Tribute", width: 340, height: 50, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        addon->DutyNameTextNode = titleNode;
        var sigCf = DutyHandler.ComputeDutyJournalDetailSignature(
            addon,
            JournalDetailOwner.ContentsFinder,
            new ContentsId { ContentType = ContentsType.Regular, Id = 243u },
            selectedTab: 4,
            Encoding.UTF8.GetBytes("Desc A"));
        var sigRf = DutyHandler.ComputeDutyJournalDetailSignature(
            addon,
            JournalDetailOwner.RaidFinder,
            new ContentsId { ContentType = ContentsType.Regular, Id = 243u },
            selectedTab: 4,
            Encoding.UTF8.GetBytes("Desc A"));
        var sigDescB = DutyHandler.ComputeDutyJournalDetailSignature(
            addon,
            JournalDetailOwner.ContentsFinder,
            new ContentsId { ContentType = ContentsType.Regular, Id = 243u },
            selectedTab: 4,
            Encoding.UTF8.GetBytes("Desc B"));
        Assert.NotEqual(sigCf, sigRf);
        Assert.NotEqual(sigCf, sigDescB);
    }

    [Fact]
    public void JournalDetailHost_ResolvesContentsFinderRaidFinderAndQuestOwners_SafelyWithSimultaneousAddons()
    {
        var cf = Alloc<AddonContentsFinder>();
        cf->AtkUnitBase.Id = 101;
        cf->AtkUnitBase.IsVisible = true;

        var rf = Alloc<AddonRaidFinder>();
        rf->AtkUnitBase.Id = 102;
        rf->AtkUnitBase.IsVisible = false;

        var journal = Alloc<AtkUnitBase>();
        journal->Id = 103;
        journal->IsVisible = true;

        var guildLeve = Alloc<AtkUnitBase>();
        guildLeve->Id = 104;
        guildLeve->IsVisible = false;

        // Simultaneous JournalDetail instances: one hosted by ContentsFinder, one by Journal.
        var jdDuty = Alloc<AtkUnitBase>();
        jdDuty->HostId = 101;

        var jdQuest = Alloc<AtkUnitBase>();
        jdQuest->HostId = 103;

        var jdRaid = Alloc<AtkUnitBase>();
        jdRaid->ParentId = 102;

        var jdGuildLeve = Alloc<AtkUnitBase>();
        jdGuildLeve->HostId = 104;

        Assert.Equal(JournalDetailOwner.ContentsFinder, JournalDetailHost.ResolveOwnerCore(jdDuty, &cf->AtkUnitBase, &rf->AtkUnitBase, journal, guildLeve));
        Assert.True(JournalDetailHost.IsDutyOwned(JournalDetailOwner.ContentsFinder));
        Assert.False(JournalDetailHost.IsQuestOrLeveOwned(JournalDetailOwner.ContentsFinder));

        Assert.Equal(JournalDetailOwner.Journal, JournalDetailHost.ResolveOwnerCore(jdQuest, &cf->AtkUnitBase, &rf->AtkUnitBase, journal, guildLeve));
        Assert.False(JournalDetailHost.IsDutyOwned(JournalDetailOwner.Journal));
        Assert.True(JournalDetailHost.IsQuestOrLeveOwned(JournalDetailOwner.Journal));
        Assert.Equal(JournalDetailHost.JournalDetailAddon, JournalDetailHost.QuestSwapperKeyFor(JournalDetailOwner.Journal));

        Assert.Equal(JournalDetailOwner.GuildLeve, JournalDetailHost.ResolveOwnerCore(jdGuildLeve, &cf->AtkUnitBase, &rf->AtkUnitBase, journal, guildLeve));
        Assert.False(JournalDetailHost.IsDutyOwned(JournalDetailOwner.GuildLeve));
        Assert.True(JournalDetailHost.IsQuestOrLeveOwned(JournalDetailOwner.GuildLeve));
        Assert.Equal(JournalDetailHost.GuildLeveJournalDetailSwapperKey, JournalDetailHost.QuestSwapperKeyFor(JournalDetailOwner.GuildLeve));

        Assert.Equal(JournalDetailOwner.RaidFinder, JournalDetailHost.ResolveOwnerCore(jdRaid, &cf->AtkUnitBase, &rf->AtkUnitBase, journal, guildLeve));
        Assert.True(JournalDetailHost.IsDutyOwned(JournalDetailOwner.RaidFinder));

        // When HostId/ParentId are unset and only RaidFinder is visible, fallback resolves RaidFinder.
        cf->AtkUnitBase.IsVisible = false;
        journal->IsVisible = false;
        guildLeve->IsVisible = false;
        rf->AtkUnitBase.IsVisible = true;
        var jdFallback = Alloc<AtkUnitBase>();
        Assert.Equal(JournalDetailOwner.RaidFinder, JournalDetailHost.ResolveOwnerCore(jdFallback, &cf->AtkUnitBase, &rf->AtkUnitBase, journal, guildLeve));

        // When only GuildLeve is visible and HostId/ParentId are unset, fallback resolves GuildLeve.
        rf->AtkUnitBase.IsVisible = false;
        guildLeve->IsVisible = true;
        Assert.Equal(JournalDetailOwner.GuildLeve, JournalDetailHost.ResolveOwnerCore(jdFallback, &cf->AtkUnitBase, &rf->AtkUnitBase, journal, guildLeve));

        // DrawNodeSwapper.IsBoundTo distinguishes the two simultaneous JournalDetail pointers.
        var swapper = CreateSwapper();
        swapper.BindAddon(DutyTextPolicy.JournalDetailAddon, jdDuty);
        Assert.True(swapper.IsBoundTo(DutyTextPolicy.JournalDetailAddon, jdDuty));
        Assert.False(swapper.IsBoundTo(DutyTextPolicy.JournalDetailAddon, jdQuest));
    }

    [Fact]
    public void LookingForGroupDetail_MapOnly_TranslatesLocationOnly()
    {
        var (surfaceLookup, dutyLookup) = CreateSampleLookups();
        var swapper = CreateSwapper();

        var detailAddon = Alloc<AddonLookingForGroupDetail>();
        var root = Alloc<AtkResNode>();
        var dutyNode = AllocTextNode("Sastasha", width: 240, height: 22);
        var locationNode = AllocTextNode("Limsa Lominsa Lower Decks", width: 280, height: 22);
        detailAddon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)dutyNode;
        dutyNode->AtkResNode.NextSiblingNode = (AtkResNode*)locationNode;
        detailAddon->DutyNameTextNode = dutyNode;
        detailAddon->LocationTextNode = locationNode;

        Assert.True(DutyHandler.TranslateLookingForGroupDetailCore(
            swapper,
            detailAddon,
            lastViewedDutyId: 4u,
            dutyLookup,
            surfaceLookup,
            translateNames: false,
            showEnglish: false,
            translateLocationPlace: true,
            mapShowEnglish: false));

        Assert.Equal("Sastasha", ReadNodeText(dutyNode));
        Assert.Equal("利姆薩·羅敏薩下層甲板", ReadNodeText(locationNode));
    }

    private static byte[] BuildSingleColRawPayload(byte[] col0)
    {
        var payload = new byte[4 + col0.Length + 1];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0u);
        Buffer.BlockCopy(col0, 0, payload, 4, col0.Length);
        return payload;
    }

    private static byte[] BuildTwoColRawPayload(byte[] col0, byte[] col1)
    {
        var payload = new byte[8 + col0.Length + 1 + col1.Length + 1];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0u);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), (uint)(col0.Length + 1));
        Buffer.BlockCopy(col0, 0, payload, 8, col0.Length);
        Buffer.BlockCopy(col1, 0, payload, 8 + col0.Length + 1, col1.Length);
        return payload;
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
        var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        var len = Math.Max(1, buf.Length - 1);
        var width = node->Width > 0 ? node->Width : (ushort)200;
        node->Height = (node->TextFlags & TextFlags.MultiLine) != 0
            ? (ushort)Math.Min(56, Math.Max(20, (len / 24 + 1) * 16))
            : (ushort)20;
        node->Width = width;
    }

    private void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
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
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();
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
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.RaidFinderAddon));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsFinderStatusAddon));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsNoteAddon));

        // Duties owned by NativePage (claimed), DutyDescriptions stays InGameText.
        // Party Finder, Raid Finder, Duty Pop, and Duty Queue addons stay idle when Duties is not in InGameText!
        config.DutySettings.Mode = DisplayMode.NativePage;
        config.DutyDescriptionSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Duties]);
        Assert.False(DutyTextPolicy.IsDutyNameInGameText(config));
        Assert.True(DutyTextPolicy.IsDutyDescriptionInGameText(config));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsFinderAddon));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.JournalDetailAddon));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsInfoAddon));
        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsNoteAddon));
        Assert.False(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.RaidFinderAddon));
        Assert.False(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsFinderConfirmAddon));
        Assert.False(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsFinderStatusAddon));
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

    [Fact]
    public void LookingForGroupDetail_MapOnly_IsAddonEnabledAndRefreshCoreMarksDirty()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.DutySettings.Mode = DisplayMode.Off;
        config.DutyDescriptionSettings.Mode = DisplayMode.Off;
        config.MapSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);

        Assert.True(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.LookingForGroupDetailAddon));
        Assert.False(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.LookingForGroupAddon));
        Assert.False(DutyTextPolicy.IsAddonEnabled(config, DutyTextPolicy.ContentsFinderAddon));

        Assert.False(DutyTextPolicy.IsAnyDutyInGameText(config));
        Assert.True(DutyTextPolicy.IsMapInGameText(config));

        var swapper = new DrawNodeSwapper();
        DutyHandler.RefreshCore(swapper, config, static _ => 0);

        Assert.True(swapper.IsDirty(DutyTextPolicy.LookingForGroupDetailAddon));
    }

    [Fact]
    public unsafe void JournalDetailHost_CachesNonZeroHostIds_SkipsZeroFallback_AndInvalidates()
    {
        JournalDetailHost.ClearCache();
        try
        {
            var addon = (AtkUnitBase*)NativeMemory.AllocZeroed((nuint)sizeof(AtkUnitBase));
            try
            {
                // Fallback (hostId=0, parentId=0) must never cache.
                var calls = 0;
                Assert.Equal(JournalDetailOwner.Journal, JournalDetailHost.ResolveOwnerWithCache(addon, () =>
                {
                    calls++;
                    return JournalDetailOwner.Journal;
                }));
                Assert.Equal(JournalDetailOwner.ContentsFinder, JournalDetailHost.ResolveOwnerWithCache(addon, () =>
                {
                    calls++;
                    return JournalDetailOwner.ContentsFinder;
                }));
                Assert.Equal(2, calls);

                // Non-zero HostId caches steady-frame resolution until invalidated.
                addon->HostId = 42;
                calls = 0;
                Assert.Equal(JournalDetailOwner.ContentsFinder, JournalDetailHost.ResolveOwnerWithCache(addon, () =>
                {
                    calls++;
                    return JournalDetailOwner.ContentsFinder;
                }));
                Assert.Equal(JournalDetailOwner.ContentsFinder, JournalDetailHost.ResolveOwnerWithCache(addon, () =>
                {
                    calls++;
                    return JournalDetailOwner.Journal;
                }));
                Assert.Equal(1, calls);

                // None is never cached.
                addon->HostId = 43;
                calls = 0;
                Assert.Equal(JournalDetailOwner.None, JournalDetailHost.ResolveOwnerWithCache(addon, () =>
                {
                    calls++;
                    return JournalDetailOwner.None;
                }));
                Assert.Equal(JournalDetailOwner.RaidFinder, JournalDetailHost.ResolveOwnerWithCache(addon, () =>
                {
                    calls++;
                    return JournalDetailOwner.RaidFinder;
                }));
                Assert.Equal(2, calls);

                // InvalidateCache clears only that addon's entries.
                addon->HostId = 42;
                JournalDetailHost.InvalidateCache(addon);
                calls = 0;
                Assert.Equal(JournalDetailOwner.Journal, JournalDetailHost.ResolveOwnerWithCache(addon, () =>
                {
                    calls++;
                    return JournalDetailOwner.Journal;
                }));
                Assert.Equal(1, calls);
            }
            finally
            {
                NativeMemory.Free(addon);
            }
        }
        finally
        {
            JournalDetailHost.ClearCache();
        }
    }

    [Fact]
    public unsafe void DrawNodeSwapper_AppendComponentTextNodes_DeduplicatesAndHandlesCycles()
    {
        var swapper = new DrawNodeSwapper();
        var addon = (AtkUnitBase*)NativeMemory.AllocZeroed((nuint)sizeof(AtkUnitBase));
        var existing = (AtkTextNode*)NativeMemory.AllocZeroed((nuint)sizeof(AtkTextNode));
        var nested = (AtkTextNode*)NativeMemory.AllocZeroed((nuint)sizeof(AtkTextNode));
        var component = (AtkComponentBase*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentBase));
        var addonNodes = (AtkResNode**)NativeMemory.AllocZeroed((nuint)sizeof(AtkResNode*));
        var compNodes = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(sizeof(AtkResNode*) * 2));
        try
        {
            existing->AtkResNode.Type = NodeType.Text;
            nested->AtkResNode.Type = NodeType.Text;
            nested->AtkResNode.NextSiblingNode = (AtkResNode*)nested; // intentional cycle
            addonNodes[0] = (AtkResNode*)existing;
            addon->UldManager.NodeList = addonNodes;
            addon->UldManager.NodeListCount = 1;

            compNodes[0] = (AtkResNode*)existing;
            compNodes[1] = (AtkResNode*)nested;
            component->UldManager.NodeList = compNodes;
            component->UldManager.NodeListCount = 2;

            var nodes = swapper.CollectTextNodes(addon);
            swapper.AppendComponentTextNodes(component);

            Assert.Equal(2, nodes.Count);
            Assert.Contains((nint)existing, nodes);
            Assert.Contains((nint)nested, nodes);
        }
        finally
        {
            NativeMemory.Free(compNodes);
            NativeMemory.Free(addonNodes);
            NativeMemory.Free(component);
            NativeMemory.Free(nested);
            NativeMemory.Free(existing);
            NativeMemory.Free(addon);
        }
    }
}
