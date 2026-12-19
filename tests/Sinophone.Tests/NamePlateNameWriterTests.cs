using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Game.Text.SeStringHandling;
using Lumina.Text.Payloads;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class NamePlateNameWriterTests
{
    [Theory]
    [InlineData("雅·修特拉", "Y'shtola", false, "雅·修特拉")]
    [InlineData("雅·修特拉", "Y'shtola", true, "雅·修特拉 (Y'shtola)")]
    [InlineData("雅·修特拉", "", true, "雅·修特拉")]
    [InlineData("Alpha", "Alpha", true, "Alpha")]
    [InlineData("Alpha", " Alpha ", true, "Alpha")]
    public void FormatNamePlateText_FormatsChineseAndOptionalEnglish(
        string chinese,
        string english,
        bool showEnglish,
        string expected)
        => Assert.Equal(expected, NamePlateNameWriter.FormatNamePlateText(chinese, english, showEnglish));

    [Fact]
    public void ReadCleanSeString_DecodesBinaryHyphenAndNonBreakingSpace()
    {
        byte[] hyphenName =
        [
            .. Encoding.UTF8.GetBytes("Omega"),
            0x02, (byte)MacroCode.Hyphen, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("M"),
        ];
        byte[] nbspName =
        [
            .. Encoding.UTF8.GetBytes("Old"),
            0x02, (byte)MacroCode.NonBreakingSpace, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Sharlayan"),
        ];

        Assert.Equal("Omega-M", NamePlateNameWriter.ReadCleanSeString(SeString.Parse(hyphenName)));
        Assert.Equal("Old Sharlayan", NamePlateNameWriter.ReadCleanSeString(SeString.Parse(nbspName)));
        Assert.Equal(string.Empty, NamePlateNameWriter.ReadCleanSeString(null));
    }

    [Fact]
    public void IdentifyNameSource_MapsGameObjectKindsToExpectedSheets()
    {
        Assert.Equal((null, 0u), NamePlateNameWriter.IdentifyNameSource(null));

        Assert.Equal(
            ("BNpcName", 512u),
            NamePlateNameWriter.IdentifyNameSource(CreateBattleNpc(ObjectKind.BattleNpc, baseId: 99, nameId: 512)));
        Assert.Equal(
            (null, 0u),
            NamePlateNameWriter.IdentifyNameSource(CreateBattleNpc(ObjectKind.BattleNpc, baseId: 99, nameId: 0)));

        Assert.Equal(
            ("ENpcResident", 1001u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.EventNpc, baseId: 1001)));
        Assert.Equal(
            (null, 0u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.EventNpc, baseId: 0)));

        Assert.Equal(
            ("EObjName", 2001u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.EventObj, baseId: 2001)));
        Assert.Equal(
            ("EObjName", 2002u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.Treasure, baseId: 2002)));
        Assert.Equal(
            ("EObjName", 2003u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.Aetheryte, baseId: 2003)));
        Assert.Equal(
            (null, 0u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.Aetheryte, baseId: 0)));

        Assert.Equal(
            ("Companion", 305u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.Companion, baseId: 305)));
        Assert.Equal(
            (null, 0u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.Companion, baseId: 0)));

        Assert.Equal(
            (null, 0u),
            NamePlateNameWriter.IdentifyNameSource(CreateGameObject(ObjectKind.Pc, baseId: 55)));
    }

    [Fact]
    public void SurfaceFor_SeparatesInteractablesAndCompanionsFromNpcNameplates()
    {
        Assert.Equal(TranslationSurface.Nameplates, NamePlateNameWriter.SurfaceFor(null));
        Assert.Equal(TranslationSurface.Nameplates, NamePlateNameWriter.SurfaceFor(CreateBattleNpc(ObjectKind.BattleNpc, 99, 512)));
        Assert.Equal(TranslationSurface.Nameplates, NamePlateNameWriter.SurfaceFor(CreateGameObject(ObjectKind.EventNpc, 1001)));
        Assert.Equal(TranslationSurface.Nameplates, NamePlateNameWriter.SurfaceFor(CreateGameObject(ObjectKind.Pc, 55)));

        Assert.Equal(TranslationSurface.Interactables, NamePlateNameWriter.SurfaceFor(CreateGameObject(ObjectKind.EventObj, 2001)));
        Assert.Equal(TranslationSurface.Interactables, NamePlateNameWriter.SurfaceFor(CreateGameObject(ObjectKind.Treasure, 2002)));
        Assert.Equal(TranslationSurface.Interactables, NamePlateNameWriter.SurfaceFor(CreateGameObject(ObjectKind.Aetheryte, 2003)));

        Assert.Equal(TranslationSurface.MinionsAndPets, NamePlateNameWriter.SurfaceFor(CreateGameObject(ObjectKind.Companion, 305)));
        Assert.Equal(
            TranslationSurface.MinionsAndPets,
            NamePlateNameWriter.SurfaceFor(CreateBattleNpc(ObjectKind.BattleNpc, 99, 512, BattleNpcSubKind.Pet)));
    }

    [Fact]
    public void IsSupportedNamePlateAndIdentifyNameSource_SkipPlayersRetainersChocoboBuddiesAndNonNpcKinds()
    {
        // Normal combatant BattleNpc, Pet, EventNpc, interactables, and Companion are supported.
        var combatant = CreateBattleNpc(ObjectKind.BattleNpc, 99, 512, BattleNpcSubKind.Combatant);
        var pet = CreateBattleNpc(ObjectKind.BattleNpc, 99, 513, BattleNpcSubKind.Pet);
        Assert.True(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.BattleNpcEnemy, combatant));
        Assert.True(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.BattleNpcFriendly, pet));
        Assert.Equal(("BNpcName", 512u), NamePlateNameWriter.IdentifyNameSource(combatant));
        Assert.Equal(("BNpcName", 513u), NamePlateNameWriter.IdentifyNameSource(pet));
        Assert.Equal(TranslationSurface.MinionsAndPets, NamePlateNameWriter.SurfaceFor(pet));

        Assert.True(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.EventNpcCompanion, CreateGameObject(ObjectKind.EventNpc, 1001)));
        Assert.True(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.EventObject, CreateGameObject(ObjectKind.EventObj, 2001)));
        Assert.True(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.Treasure, CreateGameObject(ObjectKind.Treasure, 2002)));
        Assert.True(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.EventObject, CreateGameObject(ObjectKind.Aetheryte, 2003)));
        Assert.True(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.EventNpcCompanion, CreateGameObject(ObjectKind.Companion, 305)));

        // Player-named Chocobo Buddy, BattleNpcSubKind.Player, and RaceChocobo are ALWAYS skipped.
        var buddy = CreateBattleNpc(ObjectKind.BattleNpc, 99, 789, BattleNpcSubKind.Buddy);
        var bnpcPlayer = CreateBattleNpc(ObjectKind.BattleNpc, 99, 790, BattleNpcSubKind.Player);
        var raceChocobo = CreateBattleNpc(ObjectKind.BattleNpc, 99, 791, BattleNpcSubKind.RaceChocobo);
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.BattleNpcFriendly, buddy));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.BattleNpcFriendly, bnpcPlayer));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.BattleNpcSubkind6, raceChocobo));
        Assert.Equal((null, 0u), NamePlateNameWriter.IdentifyNameSource(buddy));
        Assert.Equal((null, 0u), NamePlateNameWriter.IdentifyNameSource(bnpcPlayer));
        Assert.Equal((null, 0u), NamePlateNameWriter.IdentifyNameSource(raceChocobo));

        // Player characters, Retainers, unlinked plates (GameObject == null), GatheringPoints,
        // and HousingEventObjects never leak into Nameplates.
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.PlayerCharacter, null));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.PlayerCharacter, combatant));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.Retainer, CreateGameObject(ObjectKind.Retainer, 10)));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.Other, CreateGameObject(ObjectKind.Retainer, 10)));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.Other, CreateGameObject(ObjectKind.Pc, 55)));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.GatheringPoint, CreateGameObject(ObjectKind.GatheringPoint, 40)));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.Other, CreateGameObject(ObjectKind.HousingEventObject, 50)));
        Assert.False(NamePlateNameWriter.IsSupportedNamePlate(NamePlateKind.Other, null));
    }

    [Fact]
    public void ResolveName_PrefersSheetAndRowId_OverSharedEnglishText()
    {
        var item = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]> { [1] = ["Shield"] });
        var bnpc = new FakeSheetDescriptor("BNpcName", "Singular", true,
            new Dictionary<uint, string[]> { [42] = ["Shield"] });
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]> { [7] = ["Generic Merchant"] });

        var json = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, Dictionary<string, Dictionary<string, string[]>>>
            {
                ["BNpcName"] = new() { ["42"] = new() { ["Singular"] = ["盾衛魔像"] } },
                ["ENpcResident"] = new() { ["7"] = new() { ["Singular"] = ["雜貨商人"] } },
            },
        });

        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            writer.Write(json);
        stream.Position = 0;

        var store = TranslationStore.Load(
            [item, bnpc, enpc],
            ChineseVariant.Traditional,
            false,
            _ => stream,
            new FakePluginLog());
        Assert.NotNull(store);

        Assert.Equal("盾衛魔像", NamePlateNameWriter.ResolveName(store, "BNpcName", 42, "Wrong English"));
        Assert.Equal("雜貨商人", NamePlateNameWriter.ResolveName(store, null, 0, "Generic Merchant"));
        // Valid (sheet, rowId) that misses falls back to text lookup.
        Assert.Equal("雜貨商人", NamePlateNameWriter.ResolveName(store, "ENpcResident", 999, "Generic Merchant"));
        Assert.Null(NamePlateNameWriter.ResolveName(store, "BNpcName", 999, "Unknown"));
    }

    private static IGameObject CreateGameObject(ObjectKind kind, uint baseId)
    {
        var proxy = DispatchProxy.Create<IGameObject, GameObjectProxy>();
        var handler = (GameObjectProxy)(object)proxy;
        handler.ObjectKind = kind;
        handler.BaseId = baseId;
        return proxy;
    }

    private static IBattleNpc CreateBattleNpc(
        ObjectKind kind,
        uint baseId,
        uint nameId,
        BattleNpcSubKind battleNpcKind = BattleNpcSubKind.None)
    {
        var proxy = DispatchProxy.Create<IBattleNpc, GameObjectProxy>();
        var handler = (GameObjectProxy)(object)proxy;
        handler.ObjectKind = kind;
        handler.BaseId = baseId;
        handler.NameId = nameId;
        handler.BattleNpcKind = battleNpcKind;
        return proxy;
    }

    public class GameObjectProxy : DispatchProxy
    {
        public ObjectKind ObjectKind { get; set; }
        public uint BaseId { get; set; }
        public uint NameId { get; set; }
        public BattleNpcSubKind BattleNpcKind { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name switch
            {
                "get_ObjectKind" => ObjectKind,
                "get_BaseId" => BaseId,
                "get_NameId" => NameId,
                "get_BattleNpcKind" => BattleNpcKind,
                _ => throw new NotImplementedException(targetMethod?.Name),
            };
    }
}
