using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Unit and allocated unmanaged ATK-node tests for <see cref="TargetHudTextPolicy"/> and
/// <see cref="TargetHudHandler"/> covering <c>_TargetInfo</c>, <c>_TargetInfoMainTarget</c>,
/// <c>_TargetInfoTargetOfTarget</c>, <c>_FocusTargetInfo</c>, and <c>_EnemyList</c>.
/// </summary>
public sealed unsafe class TargetHudHandlerTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();
    private int _setTextCalls;
    private int _resizeCalls;

    public void Dispose()
    {
        _atk.Dispose();
    }

    [Fact]
    public void SupportedKindsAndSurfaces_SeparateNpcsInteractablesAndCompanions_AndSkipPlayers()
    {
        Assert.True(TargetHudTextPolicy.TryGetSurface(ObjectKind.BattleNpc, out var battleSurface));
        Assert.Equal(TranslationSurface.Nameplates, battleSurface);

        Assert.True(TargetHudTextPolicy.TryGetSurface(ObjectKind.EventNpc, out var eventNpcSurface));
        Assert.Equal(TranslationSurface.Nameplates, eventNpcSurface);

        Assert.True(TargetHudTextPolicy.TryGetSurface(ObjectKind.EventObj, out var eventObjSurface));
        Assert.Equal(TranslationSurface.Interactables, eventObjSurface);

        Assert.True(TargetHudTextPolicy.TryGetSurface(ObjectKind.Treasure, out var treasureSurface));
        Assert.Equal(TranslationSurface.Interactables, treasureSurface);

        Assert.True(TargetHudTextPolicy.TryGetSurface(ObjectKind.Aetheryte, out var aetheryteSurface));
        Assert.Equal(TranslationSurface.Interactables, aetheryteSurface);

        Assert.True(TargetHudTextPolicy.TryGetSurface(ObjectKind.GatheringPoint, out var gatheringSurface));
        Assert.Equal(TranslationSurface.Interactables, gatheringSurface);

        Assert.True(TargetHudTextPolicy.TryGetSurface(ObjectKind.Companion, out var companionSurface));
        Assert.Equal(TranslationSurface.MinionsAndPets, companionSurface);

        // Players and non-NPC/non-minion kinds are ALWAYS skipped.
        Assert.False(TargetHudTextPolicy.TryGetSurface(ObjectKind.Pc, out _));
        Assert.False(TargetHudTextPolicy.TryGetSurface(ObjectKind.Retainer, out _));
        Assert.False(TargetHudTextPolicy.TryGetSurface(ObjectKind.None, out _));
        Assert.False(TargetHudTextPolicy.TryGetSurface((IGameObject?)null, out _));

        // BattleNpcSubKind.Buddy / Player / RaceChocobo are skipped; Pet routes to MinionsAndPets.
        Assert.False(TargetHudTextPolicy.TryGetSurface(ObjectKind.BattleNpc, BattleNpcSubKind.Buddy, out _));
        Assert.False(TargetHudTextPolicy.TryGetSurface(ObjectKind.BattleNpc, BattleNpcSubKind.Player, out _));
        Assert.False(TargetHudTextPolicy.TryGetSurface(ObjectKind.BattleNpc, BattleNpcSubKind.RaceChocobo, out _));
        Assert.True(TargetHudTextPolicy.TryGetSurface(ObjectKind.BattleNpc, BattleNpcSubKind.Pet, out var petSurface));
        Assert.Equal(TranslationSurface.MinionsAndPets, petSurface);
    }

    [Fact]
    public void TryResolveEntity_UsesIdFirstBySheet_RespectsIndependentShowEnglish_AndRoutesCompanionsToMinionsAndPets()
    {
        var store = CreateSampleNameStore();
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        config.NameplateSettings.Mode = DisplayMode.InGameText;
        config.NameplateSettings.ShowEnglish = false;
        config.InteractableSettings.Mode = DisplayMode.InGameText;
        config.InteractableSettings.ShowEnglish = true;
        config.MinionAndPetSettings.Mode = DisplayMode.Off;

        // BattleNpc uses NameId -> BNpcName (NOT BaseId!).
        var battleNpc = CreateBattleNpc(baseId: 999, nameId: 42, name: "Striking Dummy");
        Assert.True(TargetHudTextPolicy.TryResolveEntity(battleNpc, config, store, out var battleCand));
        Assert.Equal("木人", battleCand.ChineseName);
        Assert.Equal("Striking Dummy", battleCand.EnglishName);
        Assert.False(battleCand.ShowEnglish);

        // EventNpc uses BaseId -> ENpcResident.
        var eventNpc = CreateGameObject(ObjectKind.EventNpc, baseId: 7, name: "Y'shtola");
        Assert.True(TargetHudTextPolicy.TryResolveEntity(eventNpc, config, store, out var npcCand));
        Assert.Equal("雅·修特拉", npcCand.ChineseName);
        Assert.False(npcCand.ShowEnglish);

        // EventObj / Treasure / Aetheryte use BaseId -> EObjName under Interactables (independent ShowEnglish).
        var aetheryte = CreateGameObject(ObjectKind.Aetheryte, baseId: 2001, name: "Aetheryte");
        Assert.True(TargetHudTextPolicy.TryResolveEntity(aetheryte, config, store, out var aetheryteCand));
        Assert.Equal("乙太之光", aetheryteCand.ChineseName);
        Assert.True(aetheryteCand.ShowEnglish);

        var treasure = CreateGameObject(ObjectKind.Treasure, baseId: 2002, name: "Treasure Coffer");
        Assert.True(TargetHudTextPolicy.TryResolveEntity(treasure, config, store, out var treasureCand));
        Assert.Equal("寶箱", treasureCand.ChineseName);
        Assert.True(treasureCand.ShowEnglish);

        var eventObj = CreateGameObject(ObjectKind.EventObj, baseId: 2003, name: "Summoning Bell");
        Assert.True(TargetHudTextPolicy.TryResolveEntity(eventObj, config, store, out var bellCand));
        Assert.Equal("傳喚鈴", bellCand.ChineseName);
        Assert.True(bellCand.ShowEnglish);

        // GatheringPoint routes to Interactables, resolves via MapLookup.TryResolveGatheringPointByEnglish,
        // and honors InteractableSettings.ShowEnglish.
        var gatheringRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["GatheringPointName"] = new()
            {
                [10u] = [Encoding.UTF8.GetBytes("礦脈"), Encoding.UTF8.GetBytes("礦脈群")],
            },
        };
        var gatheringMapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            gatheringRaw,
            englishGatheringPoints: [(10u, "Mineral Deposit", "Mineral Deposits")]);
        var gatheringLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: gatheringRaw, MapLookup: gatheringMapLookup));

        var gatheringPoint = CreateGameObject(ObjectKind.GatheringPoint, baseId: 40, name: "Mineral Deposit");
        Assert.True(TargetHudTextPolicy.TryResolveEntity(gatheringPoint, config, store: null, out var gatheringCand, lookup: gatheringLookup));
        Assert.Equal("礦脈", gatheringCand.ChineseName);
        Assert.Equal("Mineral Deposit", gatheringCand.EnglishName);
        Assert.True(gatheringCand.ShowEnglish);

        var gatheringEntity = TargetHudEntity.FromGameObject(gatheringPoint);
        Assert.NotNull(gatheringEntity);
        Assert.Equal(("GatheringPointName", 0u), TargetHudTextPolicy.IdentifyNameSource(gatheringEntity.Value));
        Assert.Equal(("Treasure", 2002u), TargetHudTextPolicy.IdentifyNameSource(new TargetHudEntity(ObjectKind.Treasure, 2002, 0, "Treasure Coffer")));

        config.InteractableSettings.ShowEnglish = false;
        Assert.True(TargetHudTextPolicy.TryResolveEntity(gatheringPoint, config, store: null, out var gatheringNoEnCand, lookup: gatheringLookup));
        Assert.False(gatheringNoEnCand.ShowEnglish);
        config.InteractableSettings.ShowEnglish = true;

        // Player is ALWAYS skipped even if their name exists in the store!
        var player = CreateGameObject(ObjectKind.Pc, baseId: 7, name: "Y'shtola");
        Assert.False(TargetHudTextPolicy.TryResolveEntity(player, config, store, out _));

        // Player-named Chocobo Companion (BattleNpcSubKind.Buddy) is ALWAYS skipped even with a valid BNpcName NameId.
        var chocoboBuddy = CreateBattleNpc(baseId: 999, nameId: 42, name: "Boko", BattleNpcSubKind.Buddy);
        Assert.False(TargetHudTextPolicy.IsEntityEnabled(config, chocoboBuddy));
        Assert.Null(TargetHudEntity.FromGameObject(chocoboBuddy));
        Assert.False(TargetHudTextPolicy.TryResolveEntity(chocoboBuddy, config, store, out _));
        Assert.False(TargetHudTextPolicy.TryResolveEntity(
            new TargetHudEntity(ObjectKind.BattleNpc, 999, 42, "Boko", BattleNpcSubKind.Buddy),
            config,
            store,
            out _));

        // Summoner/Scholar Pet (BattleNpcSubKind.Pet) respects MinionsAndPets gating (PetRenamer safety).
        var pet = CreateBattleNpc(baseId: 999, nameId: 42, name: "Striking Dummy", BattleNpcSubKind.Pet);
        Assert.False(TargetHudTextPolicy.IsEntityEnabled(config, pet));
        Assert.False(TargetHudTextPolicy.TryResolveEntity(pet, config, store, out _));
        var petEntity = TargetHudEntity.FromGameObject(pet);
        Assert.NotNull(petEntity);
        Assert.Equal(BattleNpcSubKind.Pet, petEntity.Value.BattleNpcKind);
        Assert.False(TargetHudTextPolicy.TryResolveEntity(petEntity.Value, config, store, out _));

        config.MinionAndPetSettings.Mode = DisplayMode.InGameText;
        Assert.True(TargetHudTextPolicy.IsEntityEnabled(config, pet));
        Assert.True(TargetHudTextPolicy.TryResolveEntity(pet, config, store, out var petCand));
        Assert.Equal("木人", petCand.ChineseName);
        Assert.False(petCand.ShowEnglish);
        config.MinionAndPetSettings.Mode = DisplayMode.Off;

        // Companion is skipped when MinionsAndPets is Off, and resolves via Companion BaseId when InGameText.
        var companion = CreateGameObject(ObjectKind.Companion, baseId: 305, name: "Wind-up Bahamut");
        var companionRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Companion"] = new()
            {
                [305u] = [Encoding.UTF8.GetBytes("迷你巴哈姆特"), []],
            },
        };
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: companionRaw));

        Assert.False(TargetHudTextPolicy.TryResolveEntity(companion, config, store, out _, lookup: surfaceLookup));

        config.MinionAndPetSettings.Mode = DisplayMode.InGameText;
        Assert.True(TargetHudTextPolicy.TryResolveEntity(companion, config, store, out var minionCand, lookup: surfaceLookup));
        Assert.Equal("迷你巴哈姆特", minionCand.ChineseName);
        Assert.False(minionCand.ShowEnglish);

        // MinionsAndPets stops resolving when switched Off.
        config.MinionAndPetSettings.Mode = DisplayMode.Off;
        Assert.False(TargetHudTextPolicy.TryResolveEntity(companion, config, store, out _, lookup: surfaceLookup));
        config.MinionAndPetSettings.Mode = DisplayMode.InGameText;

        // Independent surface disabling: turning off Interactables keeps Nameplates working and stops EObjName.
        config.InteractableSettings.Mode = DisplayMode.Off;
        Assert.True(TargetHudTextPolicy.TryResolveEntity(battleNpc, config, store, out _));
        Assert.False(TargetHudTextPolicy.TryResolveEntity(aetheryte, config, store, out _));

        // Value-struct TargetHudEntity path and FormatHudName edge cases.
        var entity = TargetHudEntity.FromGameObject(battleNpc);
        Assert.NotNull(entity);
        Assert.Null(TargetHudEntity.FromGameObject(player));
        var companionEntity = TargetHudEntity.FromGameObject(companion);
        Assert.NotNull(companionEntity);
        Assert.Equal(("Companion", 305u), TargetHudTextPolicy.IdentifyNameSource(companionEntity.Value));
        Assert.True(TargetHudTextPolicy.TryResolveEntity(entity.Value, config, store, out var fromEntity));
        Assert.Equal("木人", fromEntity.ChineseName);
        Assert.True(TargetHudTextPolicy.TryResolveEntity(companionEntity.Value, config, null, out var fromMinionEntity, lookup: surfaceLookup));
        Assert.Equal("迷你巴哈姆特", fromMinionEntity.ChineseName);

        Assert.Equal("木人", TargetHudTextPolicy.FormatHudName("木人", "Striking Dummy", showEnglish: false));
        Assert.Equal("木人 (Striking Dummy)", TargetHudTextPolicy.FormatHudName("木人", "Striking Dummy", showEnglish: true));
        Assert.Equal("Alpha", TargetHudTextPolicy.FormatHudName("Alpha", "Alpha", showEnglish: true));
        Assert.Equal("木人", TargetHudTextPolicy.FormatHudName("木人", " ", showEnglish: true));
    }

    [Theory]
    [InlineData("Spriggan", "Spriggan", "", "Spriggan", "")]
    [InlineData("Spriggan A", "Spriggan", "", "Spriggan", " A")]
    [InlineData("Spriggan Z", "Spriggan", "", "Spriggan", " Z")]
    [InlineData("Lv. 90 Spriggan", "Spriggan", "Lv. 90 ", "Spriggan", "")]
    [InlineData("Lv90 Spriggan", "Spriggan", "Lv90 ", "Spriggan", "")]
    [InlineData("Lv.90 Spriggan B", "Spriggan", "Lv.90 ", "Spriggan", " B")]
    [InlineData("Lv 100 Striking Dummy", "Striking Dummy", "Lv 100 ", "Striking Dummy", "")]
    [InlineData("[90] Striking Dummy", "Striking Dummy", "[90] ", "Striking Dummy", "")]
    [InlineData("\uE0BE Lv. 90 Spriggan C", "Spriggan", "\uE0BE Lv. 90 ", "Spriggan", " C")]
    [InlineData("Skywatcher", "skywatcher", "", "Skywatcher", "")]
    public void TryMatchHudNodeText_PreservesValidPrefixesAndEnemyLetterSuffixes(
        string nodeText,
        string expectedEnglish,
        string expectedPrefix,
        string expectedMatched,
        string expectedSuffix)
    {
        Assert.True(TargetHudTextPolicy.TryMatchHudNodeText(
            nodeText,
            expectedEnglish,
            out var prefix,
            out var matched,
            out var suffix));
        Assert.Equal(expectedPrefix, prefix);
        Assert.Equal(expectedMatched, matched);
        Assert.Equal(expectedSuffix, suffix);
        Assert.Equal(nodeText, prefix + matched + suffix);
    }

    [Theory]
    [InlineData("100%", "Spriggan")]
    [InlineData("99.4%", "Spriggan")]
    [InlineData("Fire IV", "Bahamut Prime")]
    [InlineData("Bahamut Prime's Wrath", "Bahamut Prime")]
    [InlineData("Spriggan AA", "Spriggan")]
    [InlineData("Spriggan a", "Spriggan")]
    [InlineData("SprigganA", "Spriggan")]
    [InlineData("Lv90Spriggan", "Spriggan")]
    [InlineData("Casting Spriggan", "Spriggan")]
    [InlineData("Spriggan\nSecond Line", "Spriggan")]
    [InlineData("Cloud Strife", "Spriggan")]
    [InlineData("00:15", "Spriggan")]
    public void TryMatchHudNodeText_RejectsUnrelatedHudNodesAndInvalidAffixes(
        string nodeText,
        string expectedEnglish)
    {
        Assert.False(TargetHudTextPolicy.TryMatchHudNodeText(nodeText, expectedEnglish, out _, out _, out _));
    }

    [Fact]
    public void TryTranslateHudNodeText_FormatsAffixesAndPrefersExactNameOverSuffixMatch()
    {
        ReadOnlySpan<ResolvedHudCandidate> candidates =
        [
            new("Spriggan", "魔石精", ShowEnglish: false),
            new("Bahamut Prime", "巴哈姆特至尊", ShowEnglish: true),
            new("Alpha I", "阿爾法 I", ShowEnglish: false),
        ];

        Assert.True(TargetHudTextPolicy.TryTranslateHudNodeText("Lv. 90 Spriggan A", candidates, out var mobA));
        Assert.Equal("Lv. 90 魔石精 A", mobA);

        Assert.True(TargetHudTextPolicy.TryTranslateHudNodeText("Lv90 Bahamut Prime", candidates, out var boss));
        Assert.Equal("Lv90 巴哈姆特至尊 (Bahamut Prime)", boss);

        // Name naturally ending with a single uppercase letter ("Alpha I") keeps its full name and any duplicate letter.
        Assert.True(TargetHudTextPolicy.TryTranslateHudNodeText("Alpha I", candidates, out var exactAlpha));
        Assert.Equal("阿爾法 I", exactAlpha);

        Assert.True(TargetHudTextPolicy.TryTranslateHudNodeText("Alpha I B", candidates, out var dupAlpha));
        Assert.Equal("阿爾法 I B", dupAlpha);

        // Unrelated HP% and castbars are never modified.
        Assert.False(TargetHudTextPolicy.TryTranslateHudNodeText("84.2%", candidates, out _));
        Assert.False(TargetHudTextPolicy.TryTranslateHudNodeText("Akh Morn", candidates, out _));
    }

    [Fact]
    public void TargetInfo_AllocatedAtkNodes_TranslatesTargetAndTargetOfTarget_LeavingHpAndCastbarIntact()
    {
        var swapper = CreateSwapper();
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;

        var targetNameNode = AllocTextNode("Lv. 90 Bahamut Prime", width: 220, height: 22, parent: root);
        var hpPercentNode = AllocTextNode("84%", width: 60, height: 20, parent: root);
        var castBarNode = AllocTextNode("Akh Morn", width: 180, height: 20, parent: root);
        var totNameNode = AllocTextNode("Alphinaud", width: 160, height: 20, parent: root);

        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)targetNameNode;
        targetNameNode->AtkResNode.NextSiblingNode = (AtkResNode*)hpPercentNode;
        hpPercentNode->AtkResNode.NextSiblingNode = (AtkResNode*)castBarNode;
        castBarNode->AtkResNode.NextSiblingNode = (AtkResNode*)totNameNode;

        ReadOnlySpan<ResolvedHudCandidate> candidates =
        [
            new("Bahamut Prime", "巴哈姆特至尊", ShowEnglish: false),
            new("Alphinaud", "阿爾菲諾", ShowEnglish: false),
        ];

        var swapped = TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoAddon,
            addon,
            candidates);

        Assert.True(swapped);
        Assert.Equal("Lv. 90 巴哈姆特至尊", ReadNodeText(targetNameNode));
        Assert.Equal("阿爾菲諾", ReadNodeText(totNameNode));
        Assert.Equal("84%", ReadNodeText(hpPercentNode));
        Assert.Equal("Akh Morn", ReadNodeText(castBarNode));

        // Persistent TargetInfo nodes MUST NOT force TextFlags.Ellipsis or OverflowHidden so
        // FFXIV's AtkTextNode::SetText never truncates the next target/player English name in-place.
        Assert.Equal(TextFlags.None, targetNameNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));
        Assert.Equal(TextFlags.None, totNameNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // Steady PreDraw SyncForDraw does ZERO SetText and ZERO ResizeNode calls.
        var setCallsBefore = _setTextCalls;
        var resizeCallsBefore = _resizeCalls;
        Assert.False(swapper.SyncForDraw(TargetHudTextPolicy.TargetInfoAddon, addon));
        Assert.Equal(setCallsBefore, _setTextCalls);
        Assert.Equal(resizeCallsBefore, _resizeCalls);

        // If the game rewrites the target node back to English, SyncForDraw re-applies Chinese with ZERO ResizeNode calls.
        WriteRawNodeText(targetNameNode, DrawNodeSwapper.ToNullTerminatedUtf8("Lv. 90 Bahamut Prime"));
        Assert.False(swapper.SyncForDraw(TargetHudTextPolicy.TargetInfoAddon, addon));
        Assert.Equal("Lv. 90 巴哈姆特至尊", ReadNodeText(targetNameNode));
        Assert.Equal(resizeCallsBefore, _resizeCalls);
    }

    [Fact]
    public void TargetHud_RefreshClearsWithoutSyncTranslate_AndCombatTicksDoNotTriggerLateNodeRescan()
    {
        var swapper = CreateSwapper();
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;

        var targetNameNode = AllocTextNode("Lv. 90 Bahamut Prime", width: 220, height: 22, parent: root);
        var hpPercentNode = AllocTextNode("84.2%", width: 60, height: 20, parent: root);
        var castBarNode = AllocTextNode("Akh Morn", width: 180, height: 20, parent: root);
        var buffTimerNode = AllocTextNode("18", width: 32, height: 20, parent: root);
        var totNameNode = AllocTextNode("Alphinaud", width: 160, height: 20, parent: root, visible: false);

        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)targetNameNode;
        targetNameNode->AtkResNode.NextSiblingNode = (AtkResNode*)hpPercentNode;
        hpPercentNode->AtkResNode.NextSiblingNode = (AtkResNode*)castBarNode;
        castBarNode->AtkResNode.NextSiblingNode = (AtkResNode*)buffTimerNode;
        buffTimerNode->AtkResNode.NextSiblingNode = (AtkResNode*)totNameNode;

        ReadOnlySpan<ResolvedHudCandidate> candidates =
        [
            new("Bahamut Prime", "巴哈姆特至尊", ShowEnglish: false),
            new("Alphinaud", "阿爾菲諾", ShowEnglish: false),
        ];

        // Initial scan swaps only the visible target node (ToT not visible yet).
        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoAddon,
            addon,
            candidates,
            out var swappedCount));
        Assert.Equal(1, swappedCount);
        Assert.Equal("Lv. 90 巴哈姆特至尊", ReadNodeText(targetNameNode));

        // Ticking HP%, castbar spell changes, and buff countdowns MUST NOT trigger a rescan!
        var setCallsBeforeTicks = _setTextCalls;
        WriteRawNodeText(hpPercentNode, DrawNodeSwapper.ToNullTerminatedUtf8("71.5%"));
        WriteRawNodeText(castBarNode, DrawNodeSwapper.ToNullTerminatedUtf8("Teraflare"));
        WriteRawNodeText(buffTimerNode, DrawNodeSwapper.ToNullTerminatedUtf8("17"));
        Assert.False(TargetHudHandler.HasUnmatchedCandidateNode(
            swapper,
            TargetHudTextPolicy.TargetInfoAddon,
            addon,
            candidates));
        Assert.False(swapper.SyncForDraw(TargetHudTextPolicy.TargetInfoAddon, addon));
        Assert.Equal(setCallsBeforeTicks, _setTextCalls);

        // Once the late ToT node becomes visible with a matching candidate, HasUnmatchedCandidateNode detects it.
        totNameNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        Assert.True(TargetHudHandler.HasUnmatchedCandidateNode(
            swapper,
            TargetHudTextPolicy.TargetInfoAddon,
            addon,
            candidates));
        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoAddon,
            addon,
            candidates,
            out swappedCount));
        Assert.Equal(2, swappedCount);
        Assert.Equal("阿爾菲諾", ReadNodeText(totNameNode));
        Assert.False(TargetHudHandler.HasUnmatchedCandidateNode(
            swapper,
            TargetHudTextPolicy.TargetInfoAddon,
            addon,
            candidates));

        // RefreshAddonCore clears swaps back to English and marks dirty without synchronous re-translation.
        Assert.False(TargetHudHandler.RefreshAddonCore(swapper, TargetHudTextPolicy.TargetInfoAddon, addon));
        Assert.True(swapper.IsDirty(TargetHudTextPolicy.TargetInfoAddon));
        Assert.Equal("Lv. 90 Bahamut Prime", ReadNodeText(targetNameNode));
        Assert.Equal("Alphinaud", ReadNodeText(totNameNode));
    }

    [Fact]
    public void TryTranslateSeString_HandlesInteriorIconsPerPayloadAndIgnoresTrailingWhitespaceAfterIcon()
    {
        ReadOnlySpan<ResolvedHudCandidate> candidates =
        [
            new("Spriggan", "魔石精", ShowEnglish: false),
            new("Omega-M", "歐米茄M", ShowEnglish: false),
        ];

        byte[] iconMacro = [0x02, (byte)MacroCode.Icon, 0x02, 0x59, 0x03];
        byte[] icon2Macro = [0x02, (byte)MacroCode.Icon2, 0x02, 0x59, 0x03];
        byte[] hyphenMacro = [0x02, (byte)MacroCode.Hyphen, 0x01, 0x03];

        // 1. Interior Icon between level badge text and target name translates the name payload while keeping Icon verbatim.
        byte[] interiorIconBytes =
        [
            .. Encoding.UTF8.GetBytes("Lv. 90 "),
            .. iconMacro,
            .. Encoding.UTF8.GetBytes("Spriggan A"),
        ];
        Assert.True(TargetHudTextPolicy.TryTranslateSeString(
            interiorIconBytes,
            candidates,
            fitHeadWithSuffix: null,
            out var interiorKey,
            out var interiorOut));
        var interiorSpan = interiorOut.AsSpan(0, interiorOut.Length - 1);
        Assert.Equal("魔石精 A", interiorKey);
        Assert.True(interiorSpan.IndexOf(iconMacro) >= 0);
        Assert.Equal("Lv. 90 魔石精 A", SeStringNodeText.DecodeSeStringPlainText(interiorSpan));

        // 2. Interior Icon2 between name and trailing suffix keeps Icon2 verbatim.
        byte[] interiorIcon2Bytes =
        [
            .. Encoding.UTF8.GetBytes("Spriggan"),
            .. icon2Macro,
            .. Encoding.UTF8.GetBytes(" A"),
        ];
        Assert.True(TargetHudTextPolicy.TryTranslateSeString(
            interiorIcon2Bytes,
            candidates,
            fitHeadWithSuffix: null,
            out _,
            out var interior2Out));
        var interior2Span = interior2Out.AsSpan(0, interior2Out.Length - 1);
        Assert.True(interior2Span.IndexOf(icon2Macro) >= 0);
        Assert.Equal("魔石精 A", SeStringNodeText.DecodeSeStringPlainText(interior2Span));

        // 3. Trailing whitespace after a trailing Icon stays on the whole-SeString path (preserving binary Hyphen match + Icon).
        byte[] trailingWhitespaceAfterIcon =
        [
            .. Encoding.UTF8.GetBytes("Omega"),
            .. hyphenMacro,
            .. Encoding.UTF8.GetBytes("M"),
            .. iconMacro,
            .. Encoding.UTF8.GetBytes(" "),
        ];
        Assert.True(TargetHudTextPolicy.TryTranslateSeString(
            trailingWhitespaceAfterIcon,
            candidates,
            fitHeadWithSuffix: null,
            out var hyphenKey,
            out var trailingOut));
        var trailingSpan = trailingOut.AsSpan(0, trailingOut.Length - 1);
        Assert.Equal("歐米茄M", hyphenKey);
        Assert.True(trailingSpan.IndexOf(iconMacro) >= 0);
        Assert.Equal("歐米茄M ", SeStringNodeText.DecodeSeStringPlainText(trailingSpan));
    }

    [Fact]
    public void TargetInfoMainTarget_TargetSwitchAndPlayerTarget_RestoresPriorSwapCleanly()
    {
        var swapper = CreateSwapper();
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 320;
        var nameNode = AllocTextNode("Striking Dummy", width: 220, height: 22, parent: root);
        var originalFlags = nameNode->TextFlags;
        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)nameNode;

        // 1. Target BattleNpc -> translates.
        ReadOnlySpan<ResolvedHudCandidate> npc1 = [new("Striking Dummy", "木人", ShowEnglish: false)];
        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoMainTargetAddon,
            addon,
            npc1));
        Assert.Equal("木人", ReadNodeText(nameNode));

        // 2. Switch to another BattleNpc -> ClearAddon restores prior node, then translates new target.
        swapper.ClearAddon(TargetHudTextPolicy.TargetInfoMainTargetAddon, addon);
        Assert.Equal("Striking Dummy", ReadNodeText(nameNode));
        Assert.Equal(originalFlags, nameNode->TextFlags);

        WriteRawNodeText(nameNode, DrawNodeSwapper.ToNullTerminatedUtf8("Spriggan A"));
        ReadOnlySpan<ResolvedHudCandidate> npc2 = [new("Spriggan", "魔石精", ShowEnglish: false)];
        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoMainTargetAddon,
            addon,
            npc2));
        Assert.Equal("魔石精 A", ReadNodeText(nameNode));

        // 3. Switch to a Player target (game overwrote node with player name, candidates is empty).
        WriteRawNodeText(nameNode, DrawNodeSwapper.ToNullTerminatedUtf8("Cloud Strife"));
        swapper.ClearAddon(TargetHudTextPolicy.TargetInfoMainTargetAddon, addon);
        Assert.False(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoMainTargetAddon,
            addon,
            ReadOnlySpan<ResolvedHudCandidate>.Empty));

        // Player name stays untouched and original node flags/width are restored.
        Assert.Equal("Cloud Strife", ReadNodeText(nameNode));
        Assert.Equal(originalFlags, nameNode->TextFlags);
        Assert.Equal((ushort)220, nameNode->Width);
    }

    [Fact]
    public void TargetOfTargetAndFocusTarget_AllocatedAtkNodes_TranslateAndRestoreOnDisable()
    {
        var swapper = CreateSwapper();

        // _TargetInfoTargetOfTarget: EventNpc with ShowEnglish=true.
        var totAddon = Alloc<AtkUnitBase>();
        var totRoot = Alloc<AtkResNode>();
        totRoot->Width = 260;
        var totNode = AllocTextNode("Y'shtola", width: 200, height: 20, parent: totRoot);
        totAddon->RootNode = totRoot;
        totRoot->ChildNode = (AtkResNode*)totNode;

        ReadOnlySpan<ResolvedHudCandidate> totCands = [new("Y'shtola", "雅·修特拉", ShowEnglish: true)];
        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoTargetOfTargetAddon,
            totAddon,
            totCands));
        Assert.Equal("雅·修特拉 (Y'shtola)", ReadNodeText(totNode));

        // _FocusTargetInfo: Interactable (Aetheryte) with ShowEnglish=true.
        var focusAddon = Alloc<AtkUnitBase>();
        var focusRoot = Alloc<AtkResNode>();
        focusRoot->Width = 260;
        var focusNode = AllocTextNode("Aetheryte", width: 200, height: 20, parent: focusRoot);
        focusAddon->RootNode = focusRoot;
        focusRoot->ChildNode = (AtkResNode*)focusNode;

        ReadOnlySpan<ResolvedHudCandidate> focusCands = [new("Aetheryte", "乙太之光", ShowEnglish: true)];
        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.FocusTargetInfoAddon,
            focusAddon,
            focusCands));
        Assert.Equal("乙太之光 (Aetheryte)", ReadNodeText(focusNode));

        // ClearAddon (disable/dispose) restores exact original English text on both addons.
        swapper.ClearAddon(TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, totAddon);
        swapper.ClearAddon(TargetHudTextPolicy.FocusTargetInfoAddon, focusAddon);
        Assert.Equal("Y'shtola", ReadNodeText(totNode));
        Assert.Equal("Aetheryte", ReadNodeText(focusNode));
    }

    [Fact]
    public void EnemyList_AllocatedAtkComponentRows_TranslatesVisibleEnemyNamesAndPreservesSuffixes()
    {
        var swapper = CreateSwapper();
        var addon = Alloc<AddonEnemyList>();
        addon->EnemyCount = 3;

        var root = Alloc<AtkResNode>();
        root->Width = 240;
        addon->AtkUnitBase.RootNode = root;

        var row0 = AllocComponentRow("Spriggan A", "Stone", rowWidth: 200, visible: true, out var row0Name, out var row0Cast);
        var row1 = AllocComponentRow("Spriggan B", "", rowWidth: 200, visible: true, out var row1Name, out _);
        var row2 = AllocComponentRow("Lv. 50 Puk", "Windburst", rowWidth: 200, visible: true, out var row2Name, out var row2Cast);
        var hiddenRow = AllocComponentRow("Spriggan C", "", rowWidth: 200, visible: false, out var hiddenRowName, out _);

        root->ChildNode = (AtkResNode*)row0;
        row0->AtkResNode.NextSiblingNode = (AtkResNode*)row1;
        row1->AtkResNode.NextSiblingNode = (AtkResNode*)row2;
        row2->AtkResNode.NextSiblingNode = (AtkResNode*)hiddenRow;

        ReadOnlySpan<ResolvedHudCandidate> enemies =
        [
            new("Spriggan", "魔石精", ShowEnglish: false),
            new("Puk", "風精", ShowEnglish: false),
        ];

        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.EnemyListAddon,
            &addon->AtkUnitBase,
            enemies));

        Assert.Equal("魔石精 A", ReadNodeText(row0Name));
        Assert.Equal("Stone", ReadNodeText(row0Cast));
        Assert.Equal("魔石精 B", ReadNodeText(row1Name));
        Assert.Equal("Lv. 50 風精", ReadNodeText(row2Name));
        Assert.Equal("Windburst", ReadNodeText(row2Cast));
        // Invisible row is skipped.
        Assert.Equal("Spriggan C", ReadNodeText(hiddenRowName));

        // Enemy list uses PreserveLayout + C# TextFitter (never forces TextFlags.Ellipsis on persistent rows).
        Assert.Equal(TextFlags.None, row0Name->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // Clean restore on hide/disable.
        swapper.ClearAddon(TargetHudTextPolicy.EnemyListAddon, &addon->AtkUnitBase);
        Assert.Equal("Spriggan A", ReadNodeText(row0Name));
        Assert.Equal("Spriggan B", ReadNodeText(row1Name));
        Assert.Equal("Lv. 50 Puk", ReadNodeText(row2Name));
    }

    [Fact]
    public void TargetHud_PreservesSuffixUnderNarrowTruncation_DecodesSeStringMacros_AndDetectsLateRows()
    {
        var swapper = CreateSwapper();
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;
        addon->RootNode = root;

        // 1. Narrow enemy-list row (width 96 >= 80): TextFitter trims the name head while reserving
        //    trailing duplicate-enemy letter " A", and NEVER sets TextFlags.Ellipsis.
        var narrowEnemyNode = AllocTextNode(
            "Extremely Long Boss Name A",
            width: 96,
            height: 20,
            parent: root,
            flags: TextFlags.Edge);

        // 2. AutoAdjustNodeSize target header uses GrowSingleLine (also never forces Ellipsis).
        var autoHeaderNode = AllocTextNode(
            "Omega-M",
            width: 60,
            height: 22,
            parent: root,
            flags: TextFlags.AutoAdjustNodeSize | TextFlags.Edge);

        // 3. Binary SeString Hyphen (02 1F 01 03) + outer ColorType macro envelope.
        byte[] colorPrefix = [0x02, (byte)MacroCode.ColorType, 0x03, 0xF4, 0x01, 0x03];
        byte[] colorSuffix = [0x02, (byte)MacroCode.ColorType, 0x01, 0x03];
        byte[] hyphenMacro = [0x02, (byte)MacroCode.Hyphen, 0x01, 0x03];
        byte[] nbspMacro = [0x02, (byte)MacroCode.NonBreakingSpace, 0x01, 0x03];
        var seHyphenBytes = colorPrefix
            .Concat(Encoding.UTF8.GetBytes("Lv. 90 Omega"))
            .Concat(hyphenMacro)
            .Concat(Encoding.UTF8.GetBytes("M B"))
            .Concat(colorSuffix)
            .Append((byte)0)
            .ToArray();
        WriteRawNodeText(autoHeaderNode, seHyphenBytes);

        var nbspNode = AllocTextNode("Old Sharlayan", width: 220, height: 20, parent: root);
        WriteRawNodeText(
            nbspNode,
            Encoding.UTF8.GetBytes("Old")
                .Concat(nbspMacro)
                .Concat(Encoding.UTF8.GetBytes("Guard"))
                .Append((byte)0)
                .ToArray());

        // 4. Initially hidden late-populated row (simulating late ToT / Enemy[1]).
        var lateRowNode = AllocTextNode("Spriggan C", width: 180, height: 20, parent: root, visible: false);

        root->ChildNode = (AtkResNode*)narrowEnemyNode;
        narrowEnemyNode->AtkResNode.NextSiblingNode = (AtkResNode*)autoHeaderNode;
        autoHeaderNode->AtkResNode.NextSiblingNode = (AtkResNode*)nbspNode;
        nbspNode->AtkResNode.NextSiblingNode = (AtkResNode*)lateRowNode;

        // Verify IGameObject.Name with binary SeHyphenPayload decodes to ASCII '-' for matching.
        var hyphenNpc = CreateBattleNpcWithSeString(
            baseId: 10,
            nameId: 42,
            SeString.Parse([.. Encoding.UTF8.GetBytes("Omega"), 0x02, (byte)MacroCode.Hyphen, 0x01, 0x03, .. Encoding.UTF8.GetBytes("M")]));
        var entity = TargetHudEntity.FromGameObject(hyphenNpc);
        Assert.NotNull(entity);
        Assert.Equal("Omega-M", entity.Value.EnglishName);

        ReadOnlySpan<ResolvedHudCandidate> candidates =
        [
            new("Extremely Long Boss Name", "非常長的頭目名稱測試", ShowEnglish: true),
            new("Omega-M", "歐米茄M", ShowEnglish: false),
            new("Old Guard", "老衛兵", ShowEnglish: false),
            new("Spriggan", "魔石精", ShowEnglish: false),
        ];

        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoAddon,
            addon,
            candidates));

        // Narrow row preserved trailing " A" suffix and never forced Ellipsis.
        var narrowResult = ReadNodeText(narrowEnemyNode);
        Assert.EndsWith(" A", narrowResult, StringComparison.Ordinal);
        Assert.Contains("非常", narrowResult, StringComparison.Ordinal);
        Assert.Equal(TextFlags.None, narrowEnemyNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // Binary SeString Hyphen matched and preserved outer ColorType macros verbatim.
        var headerBytes = autoHeaderNode->NodeText.AsSpan();
        Assert.True(headerBytes[..colorPrefix.Length].SequenceEqual(colorPrefix));
        Assert.True(headerBytes[^colorSuffix.Length..].SequenceEqual(colorSuffix));
        Assert.Equal("Lv. 90 歐米茄M B", SeStringNodeText.ReadNodePlainText(autoHeaderNode));
        Assert.Equal(TextFlags.None, autoHeaderNode->TextFlags & TextFlags.Ellipsis);

        // Binary NonBreakingSpace matched cleanly.
        Assert.Equal("老衛兵", ReadNodeText(nbspNode));

        // Late-populated row starts hidden (skipped); when it becomes visible, fingerprint changes!
        Assert.Equal("Spriggan C", ReadNodeText(lateRowNode));
        var fpBefore = swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: false);
        lateRowNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        var fpAfter = swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: false);
        Assert.NotEqual(fpBefore, fpAfter);

        Assert.True(TargetHudHandler.TranslateHudAddonCore(
            swapper,
            TargetHudTextPolicy.TargetInfoAddon,
            addon,
            candidates));
        Assert.Equal("魔石精 C", ReadNodeText(lateRowNode));
    }

    private AtkComponentNode* AllocComponentRow(
        string enemyName,
        string castName,
        ushort rowWidth,
        bool visible,
        out AtkTextNode* nameNode,
        out AtkTextNode* castNode)
    {
        var compNode = Alloc<AtkComponentNode>();
        compNode->AtkResNode.Type = (NodeType)1001;
        compNode->AtkResNode.Width = rowWidth;
        compNode->AtkResNode.Height = 24;
        if (visible)
            compNode->AtkResNode.NodeFlags = NodeFlags.Visible;

        var comp = Alloc<AtkComponentBase>();
        compNode->Component = comp;

        nameNode = AllocTextNode(enemyName, width: 150, height: 20, parent: (AtkResNode*)compNode, visible: visible);
        castNode = AllocTextNode(castName, width: 120, height: 18, parent: (AtkResNode*)compNode, visible: visible);

        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(sizeof(AtkResNode*) * 2));
        _atk.Track((nint)nodeList);
        nodeList[0] = (AtkResNode*)nameNode;
        nodeList[1] = (AtkResNode*)castNode;

        comp->UldManager.NodeList = nodeList;
        comp->UldManager.NodeListCount = 2;

        return compNode;
    }

    private DrawNodeSwapper CreateSwapper()
    {
        var ops = new DrawNodeOperations(
            (node, utf8) =>
            {
                _setTextCalls++;
                WriteRawNodeText(node, utf8);
            },
            node => _resizeCalls++,
            (AtkTextNode* node, out ushort width, out ushort height) =>
            {
                var text = ReadNodeText(node);
                width = (ushort)Math.Clamp(text.Length * 8, 16, 400);
                height = Math.Max(node->Height, (ushort)18);
            },
            (_, text) => ((ushort)Math.Clamp(text.Length * 8, 8, 400), (ushort)18));
        return new DrawNodeSwapper(ops);
    }

    private AtkTextNode* AllocTextNode(
        string initialText,
        ushort width,
        ushort height,
        AtkResNode* parent = null,
        bool visible = true,
        TextFlags flags = TextFlags.None)
    {
        var node = Alloc<AtkTextNode>();
        node->AtkResNode.Type = NodeType.Text;
        node->AtkResNode.NodeFlags = visible ? NodeFlags.Visible : (NodeFlags)0;
        node->AtkResNode.ParentNode = parent;
        node->Width = width;
        node->Height = height;
        node->FontSize = 14;
        node->LineSpacing = 16;
        node->TextFlags = flags;
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(initialText));
        return node;
    }

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();

    private static TranslationStore CreateSampleNameStore()
    {
        var bnpc = new FakeSheetDescriptor("BNpcName", "Singular", true,
            new Dictionary<uint, string[]>
            {
                [42] = ["Striking Dummy"],
                [43] = ["Spriggan"],
            });
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]>
            {
                [7] = ["Y'shtola"],
            });
        var eobj = new FakeSheetDescriptor("EObjName", "Singular", true,
            new Dictionary<uint, string[]>
            {
                [2001] = ["Aetheryte"],
                [2002] = ["Treasure Coffer"],
                [2003] = ["Summoning Bell"],
            });

        var json = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, Dictionary<string, Dictionary<string, string[]>>>
            {
                ["BNpcName"] = new()
                {
                    ["42"] = new() { ["Singular"] = ["木人"] },
                    ["43"] = new() { ["Singular"] = ["魔石精"] },
                },
                ["ENpcResident"] = new()
                {
                    ["7"] = new() { ["Singular"] = ["雅·修特拉"] },
                },
                ["EObjName"] = new()
                {
                    ["2001"] = new() { ["Singular"] = ["乙太之光"] },
                    ["2002"] = new() { ["Singular"] = ["寶箱"] },
                    ["2003"] = new() { ["Singular"] = ["傳喚鈴"] },
                },
            },
        });

        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            writer.Write(json);
        stream.Position = 0;

        var store = TranslationStore.Load(
            [bnpc, enpc, eobj],
            ChineseVariant.Traditional,
            false,
            _ => stream,
            new FakePluginLog());
        Assert.NotNull(store);
        return store;
    }

    private static IGameObject CreateGameObject(ObjectKind kind, uint baseId, string name)
    {
        var proxy = DispatchProxy.Create<IGameObject, TargetGameObjectProxy>();
        var handler = (TargetGameObjectProxy)(object)proxy;
        handler.ObjectKind = kind;
        handler.BaseId = baseId;
        handler.Name = new SeStringBuilder().AddText(name).Build();
        return proxy;
    }

    private static IBattleNpc CreateBattleNpc(
        uint baseId,
        uint nameId,
        string name,
        BattleNpcSubKind battleNpcKind = BattleNpcSubKind.None)
        => CreateBattleNpcWithSeString(baseId, nameId, new SeStringBuilder().AddText(name).Build(), battleNpcKind);

    private static IBattleNpc CreateBattleNpcWithSeString(
        uint baseId,
        uint nameId,
        SeString name,
        BattleNpcSubKind battleNpcKind = BattleNpcSubKind.None)
    {
        var proxy = DispatchProxy.Create<IBattleNpc, TargetGameObjectProxy>();
        var handler = (TargetGameObjectProxy)(object)proxy;
        handler.ObjectKind = ObjectKind.BattleNpc;
        handler.BaseId = baseId;
        handler.NameId = nameId;
        handler.Name = name;
        handler.BattleNpcKind = battleNpcKind;
        return proxy;
    }

    public class TargetGameObjectProxy : DispatchProxy
    {
        public ObjectKind ObjectKind { get; set; }
        public uint BaseId { get; set; }
        public uint NameId { get; set; }
        public SeString Name { get; set; } = SeString.Empty;
        public BattleNpcSubKind BattleNpcKind { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name switch
            {
                "get_ObjectKind" => ObjectKind,
                "get_BaseId" => BaseId,
                "get_NameId" => NameId,
                "get_Name" => Name,
                "get_BattleNpcKind" => BattleNpcKind,
                _ => throw new NotImplementedException(targetMethod?.Name),
            };
    }
}

[Collection("NativeUiRuntime")]
public sealed class TargetHudGatingTests : IDisposable
{
    private readonly bool _wasServing = NativeUiRuntime.Serving;

    public void Dispose()
    {
        NativeUiRuntime.Serving = _wasServing;
        NativeUiRuntime.SetServed(null);
    }

    [Fact]
    public void SurfaceGating_GatesNamesAndInteractablesIndependently_AndYieldsWhenNativePageClaims()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.NameplateSettings.Mode = DisplayMode.InGameText;
        config.InteractableSettings.Mode = DisplayMode.Off;

        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(TargetHudTextPolicy.IsNameplatesInGameText(config));
        Assert.False(TargetHudTextPolicy.IsInteractablesInGameText(config));
        Assert.True(TargetHudTextPolicy.IsAnyHudTargetInGameText(config));
        Assert.True(TargetHudTextPolicy.IsEntityEnabled(config, ObjectKind.BattleNpc));
        Assert.False(TargetHudTextPolicy.IsEntityEnabled(config, ObjectKind.Aetheryte));

        // Names claimed by NativePage -> Nameplates yields while Interactables stays active.
        config.NameplateSettings.Mode = DisplayMode.NativePage;
        config.InteractableSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Names]);
        Assert.False(TargetHudTextPolicy.IsNameplatesInGameText(config));
        Assert.True(TargetHudTextPolicy.IsInteractablesInGameText(config));
        Assert.False(TargetHudTextPolicy.IsEntityEnabled(config, ObjectKind.EventNpc));
        Assert.True(TargetHudTextPolicy.IsEntityEnabled(config, ObjectKind.EventObj));

        // Interactables claimed by NativePage -> Interactables yields while Nameplates stays active.
        config.NameplateSettings.Mode = DisplayMode.InGameText;
        config.InteractableSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.SetServed([NativeComponent.Interactables]);
        Assert.True(TargetHudTextPolicy.IsNameplatesInGameText(config));
        Assert.False(TargetHudTextPolicy.IsInteractablesInGameText(config));

        // PageAllSheets while serving claims both -> both yield.
        config.PageAllSheets = true;
        NativeUiRuntime.SetServed([NativeComponent.Names, NativeComponent.Interactables]);
        Assert.False(TargetHudTextPolicy.IsNameplatesInGameText(config));
        Assert.False(TargetHudTextPolicy.IsInteractablesInGameText(config));
        Assert.False(TargetHudTextPolicy.IsAnyHudTargetInGameText(config));

        // Master switch off disables both.
        config.PageAllSheets = false;
        config.NameplateSettings.Mode = DisplayMode.InGameText;
        config.InteractableSettings.Mode = DisplayMode.InGameText;
        config.Enabled = false;
        Assert.False(TargetHudTextPolicy.IsAnyHudTargetInGameText(config));
    }

    [Fact]
    public void TryTranslateSeString_RejectsTruncatedOddColorAndNonBenignInteriorMacros()
    {
        ReadOnlySpan<ResolvedHudCandidate> candidates = [new("Spriggan", "魔石精", ShowEnglish: false)];

        byte[] truncated = [0x02, 0x13, 0x05, 0x01];
        Assert.False(TargetHudTextPolicy.TryTranslateSeString(truncated, candidates, null, out _, out _));

        byte[] colorOn = [0x02, (byte)MacroCode.ColorType, 0x03, 0xF4, 0x01, 0x03];
        byte[] oddColor = [.. "Spri"u8, .. colorOn, .. "ggan"u8];
        Assert.False(TargetHudTextPolicy.TryTranslateSeString(oddColor, candidates, null, out _, out _));

        byte[] link = [0x02, (byte)MacroCode.Link, 0x02, 0x01, 0x03];
        byte[] withLink = [.. "Spri"u8, .. link, .. "ggan"u8];
        Assert.False(TargetHudTextPolicy.TryTranslateSeString(withLink, candidates, null, out _, out _));
    }

    [Fact]
    public void MatchesAnyCandidate_MatchesPlainMacroAndIconSplitPayloads_WithoutFalsePositives()
    {
        ReadOnlySpan<ResolvedHudCandidate> candidates =
        [
            new("Spriggan", "魔石精", ShowEnglish: false),
            new("Old Guard", "老衛兵", ShowEnglish: false),
        ];

        Assert.True(TargetHudTextPolicy.MatchesAnyCandidate("Spriggan"u8, candidates));
        Assert.True(TargetHudTextPolicy.MatchesAnyCandidate("Lv. 90 Spriggan B"u8, candidates));
        Assert.False(TargetHudTextPolicy.MatchesAnyCandidate("99%"u8, candidates));
        Assert.False(TargetHudTextPolicy.MatchesAnyCandidate("魔石精"u8, candidates));
        Assert.False(TargetHudTextPolicy.MatchesAnyCandidate("Line1\nSpriggan"u8, candidates));

        byte[] nbspMacro = [0x02, (byte)MacroCode.NonBreakingSpace, 0x01, 0x03];
        byte[] withNbsp = [.. "Old"u8, .. nbspMacro, .. "Guard"u8];
        Assert.True(TargetHudTextPolicy.MatchesAnyCandidate(withNbsp, candidates));

        byte[] iconMacro = [0x02, (byte)MacroCode.Icon, 0x02, 0x01, 0x03];
        byte[] iconSplit = [.. "Lv. 90 "u8, .. iconMacro, .. "Spriggan"u8];
        Assert.True(TargetHudTextPolicy.MatchesAnyCandidate(iconSplit, candidates));
    }

    [Fact]
    public void TryResolveEntity_PetUsesCollectibleLookupFallback()
    {
        var rawPet = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Pet"] = new()
            {
                [1u] = [Encoding.UTF8.GetBytes("黃寶石獸")],
            },
        };
        var collectibles = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            rawPet,
            englishPets: [(1u, "Topaz Carbuncle")]);
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(CollectibleLookup: collectibles));

        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.MinionAndPetSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);

        var entity = new TargetHudEntity(ObjectKind.BattleNpc, BaseId: 0, NameId: 9999, "Topaz Carbuncle", BattleNpcSubKind.Pet);
        Assert.True(TargetHudTextPolicy.TryResolveEntity(entity, config, store: null, out var candidate, lookup: lookup));
        Assert.Equal("黃寶石獸", candidate.ChineseName);
    }
}
