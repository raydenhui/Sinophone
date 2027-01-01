namespace Sinophone.Data;

/// <summary>
/// Describes one Lumina sheet we translate, plus how to pull its text fields
/// out of a row so the English text can be used as a lookup key.
/// </summary>
public interface ISheetDescriptor
{
    /// <summary>Sheet name, matching the key used in the generated artifact.</summary>
    string Name { get; }

    /// <summary>Row property name that holds the text, matching the artifact field name.</summary>
    string FieldName { get; }

    /// <summary>True when this sheet holds speaker / actor names instead of dialogue.</summary>
    bool IsNameSheet { get; }

    /// <summary>
    /// Extracts the English text slots for a row. Each slot holds one string per
    /// conditional branch, because a row with a gender conditional shows different
    /// text to different players. Empty when the row is unusable.
    /// </summary>
    bool TryExtract(uint rowId, out IReadOnlyList<IReadOnlyList<string>> texts);
}

/// <summary>
/// Optional descriptor support for Addon rows whose raw SeString keeps the
/// IntegerParameter / StringParameter macro indices.
/// </summary>
public interface IParameterizedTemplateDescriptor : ISheetDescriptor
{
    bool TryBuildTemplate(uint rowId, out AddonParameterTemplate template);

    bool TryExtractWithTemplate(
        uint rowId,
        out IReadOnlyList<IReadOnlyList<string>> texts,
        out AddonParameterTemplate? template)
    {
        template = null;
        if (!TryExtract(rowId, out texts))
            return false;

        if (TryBuildTemplate(rowId, out var built))
            template = built;

        return true;
    }
}

public sealed record AddonParameterTemplate(string Template, int[] ParameterIndices);

/// <summary>
/// Typed implementation of <see cref="ISheetDescriptor"/> bound to one Lumina sheet.
/// </summary>
public sealed class SheetDescriptor<T> : ISheetDescriptor, IParameterizedTemplateDescriptor where T : struct, IExcelRow<T>
{
    private readonly ExcelSheet<T>? _sheet;
    private readonly Func<T, IReadOnlyList<IReadOnlyList<string>>> _extract;
    private readonly Func<T, ReadOnlySeString>? _templateSource;

    public SheetDescriptor(
        string name,
        string fieldName,
        bool isNameSheet,
        ExcelSheet<T>? sheet,
        Func<T, IReadOnlyList<IReadOnlyList<string>>> extract,
        Func<T, ReadOnlySeString>? templateSource = null)
    {
        Name = name;
        FieldName = fieldName;
        IsNameSheet = isNameSheet;
        _sheet = sheet;
        _extract = extract;
        _templateSource = templateSource;
    }

    public string Name { get; }

    public string FieldName { get; }

    public bool IsNameSheet { get; }

    public bool TryBuildTemplate(uint rowId, out AddonParameterTemplate template)
    {
        template = null!;

        if (_templateSource is null || _sheet is null)
            return false;

        var row = _sheet.GetRowOrDefault(rowId);
        if (row is null)
            return false;

        var raw = _templateSource(row.Value);
        return AddonParameterTemplateFactory.TryBuild(raw.AsSpan(), out template);
    }

    public bool TryExtract(uint rowId, out IReadOnlyList<IReadOnlyList<string>> texts)
    {
        texts = Array.Empty<IReadOnlyList<string>>();

        if (_sheet is null)
            return false;

        var row = _sheet.GetRowOrDefault(rowId);
        if (row is null)
            return false;

        var extracted = _extract(row.Value);
        if (extracted.Count == 0)
            return false;

        texts = extracted;
        return true;
    }

    public bool TryExtractWithTemplate(
        uint rowId,
        out IReadOnlyList<IReadOnlyList<string>> texts,
        out AddonParameterTemplate? template)
    {
        texts = Array.Empty<IReadOnlyList<string>>();
        template = null;

        if (_sheet is null)
            return false;

        var row = _sheet.GetRowOrDefault(rowId);
        if (row is null)
            return false;

        var extracted = _extract(row.Value);
        if (extracted.Count == 0)
            return false;

        texts = extracted;
        if (_templateSource is not null
            && AddonParameterTemplateFactory.TryBuild(_templateSource(row.Value).AsSpan(), out var built))
        {
            template = built;
        }

        return true;
    }
}

/// <summary>
/// Live client sheets indexed by <see cref="TranslationStore"/>. Keep every entry in sync with
/// <see cref="RawExdTranslationLoader.SheetSpecs"/>.
/// </summary>
public static class SheetCatalog
{
    public static IReadOnlyList<ISheetDescriptor> Create(IDataManager dataManager)
    {
        var descriptors = new List<ISheetDescriptor>(80);

        Add<DefaultTalk>(dataManager, descriptors, "DefaultTalk", "Text", false,
            static row => ExtractCollection(row.Text));
        Add<Warp>(dataManager, descriptors, "Warp", "Name", false,
            static row => ExtractSingle(row.Name));
        Add<Warp>(dataManager, descriptors, "Warp", "Question", false,
            static row => ExtractSingle(row.Question));
        Add<Balloon>(dataManager, descriptors, "Balloon", "Dialogue", false,
            static row => ExtractSingle(row.Dialogue));
        Add<NpcYell>(dataManager, descriptors, "NpcYell", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<InstanceContentTextData>(dataManager, descriptors, "InstanceContentTextData", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<ContentTalk>(dataManager, descriptors, "ContentTalk", "Text", false,
            static row => ExtractSingle(row.Text));
        // A row holds three spoken lines (Text, Unknown0, Unknown1); indexing only the first
        // left two thirds of the sheet's lines English.
        Add<SnipeTalk>(dataManager, descriptors, "SnipeTalk", "Text", false,
            static row => ExtractSlots(row.Text, row.Unknown0, row.Unknown1));
        Add<GuildleveAssignmentTalk>(dataManager, descriptors, "GuildleveAssignmentTalk", "Talk", false,
            static row => ExtractCollection(row.Talk));
        Add<CraftLeveTalk>(dataManager, descriptors, "CraftLeveTalk", "Talk", false,
            static row => ExtractCollection(row.Talk));

        Add<GoldSaucerTextData>(dataManager, descriptors, "GoldSaucerTextData", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<CSBonusTextData>(dataManager, descriptors, "CSBonusTextData", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<RideShootingTextData>(dataManager, descriptors, "RideShootingTextData", "String", false,
            static row => ExtractSingle(row.String));
        Add<QuickChatTransient>(dataManager, descriptors, "QuickChatTransient", "Text", false,
            static row => ExtractSingle(row.TextOutput));
        Add<PublicContentTextData>(dataManager, descriptors, "PublicContentTextData", "TextData", false,
            static row => ExtractSingle(row.TextData));
        Add<PartyContentTextData>(dataManager, descriptors, "PartyContentTextData", "Data", false,
            static row => ExtractSingle(row.Data));

        // HWDDevLevelWebText and InclusionShopWelcomText expose unnamed columns, which Lumina
        // surfaces as Unknown0 and Unknown1.
        Add<GimmickTalk>(dataManager, descriptors, "GimmickTalk", "Message", false,
            static row => ExtractSingle(row.Message));
        Add<GimmickBill>(dataManager, descriptors, "GimmickBill", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<GimmickYesNo>(dataManager, descriptors, "GimmickYesNo", "Message", false,
            static row => ExtractSingle(row.Message));
        Add<GimmickYesNo>(dataManager, descriptors, "GimmickYesNo", "YesButton", false,
            static row => ExtractSingle(row.YesButton));
        Add<GimmickYesNo>(dataManager, descriptors, "GimmickYesNo", "NoButton", false,
            static row => ExtractSingle(row.NoButton));
        Add<GoldSaucerTalk>(dataManager, descriptors, "GoldSaucerTalk", "Message", false,
            static row => ExtractSingle(row.Message));
        Add<GoldSaucerTalk>(dataManager, descriptors, "GoldSaucerTalk", "ChoicesText", false,
            static row => ExtractCollection(row.ChoicesText));
        Add<MassivePcContentTextData>(dataManager, descriptors, "MassivePcContentTextData", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<WKSMissionText>(dataManager, descriptors, "WKSMissionText", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<WKSText>(dataManager, descriptors, "WKSText", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<WKSEmergencyInfoText>(dataManager, descriptors, "WKSEmergencyInfoText", "Text", false,
            static row => ExtractSingle(row.Text));
        Add<HWDDevLevelWebText>(dataManager, descriptors, "HWDDevLevelWebText", "Unknown0", false,
            static row => ExtractSingle(row.Unknown0));
        Add<HWDDevLevelWebText>(dataManager, descriptors, "HWDDevLevelWebText", "Unknown1", false,
            static row => ExtractSingle(row.Unknown1));
        Add<InclusionShopWelcomText>(dataManager, descriptors, "InclusionShopWelcomText", "Unknown0", false,
            static row => ExtractSingle(row.Unknown0));
        Add<AnimaWeapon5SpiritTalkParam>(dataManager, descriptors, "AnimaWeapon5SpiritTalkParam", "Prologue", false,
            static row => ExtractSingle(row.Prologue));
        Add<AnimaWeapon5SpiritTalkParam>(dataManager, descriptors, "AnimaWeapon5SpiritTalkParam", "Epilogue", false,
            static row => ExtractSingle(row.Epilogue));
        Add<AnimaWeaponFUITalkParam>(dataManager, descriptors, "AnimaWeaponFUITalkParam", "Prologue", false,
            static row => ExtractSingle(row.Prologue));
        Add<AnimaWeaponFUITalkParam>(dataManager, descriptors, "AnimaWeaponFUITalkParam", "Epilogue", false,
            static row => ExtractSingle(row.Epilogue));
        Add<FateEvent>(dataManager, descriptors, "FateEvent", "Text", false,
            static row => ExtractCollection(row.Text));

        Add<Addon>(dataManager, descriptors, "Addon", "Text", false,
            static row => ExtractSingle(row.Text),
            static row => row.Text);
        // Indexed after Addon so Addon keeps priority on shared short UI labels.
        Add<Error>(dataManager, descriptors, "Error", "Unknown0", false,
            static row => ExtractSingle(row.Unknown0),
            static row => row.Unknown0);
        Add<Lobby>(dataManager, descriptors, "Lobby", "Text", false,
            static row => ExtractSingle(row.Text),
            static row => row.Text);

        // Selection dialog menu and warp sheets. Indexed after DefaultTalk and Addon so
        // canonical dialogue and UI labels keep priority on any shared short text.
        Add<WarpLogic>(dataManager, descriptors, "WarpLogic", "Question", false,
            static row => ExtractSingle(row.Question));
        Add<WarpLogic>(dataManager, descriptors, "WarpLogic", "ResponseYes", false,
            static row => ExtractSingle(row.ResponseYes));
        Add<WarpLogic>(dataManager, descriptors, "WarpLogic", "ResponseNo", false,
            static row => ExtractSingle(row.ResponseNo));
        Add<CustomTalk>(dataManager, descriptors, "CustomTalk", "MainOption", false,
            static row => ExtractSingle(row.MainOption));
        Add<CustomTalk>(dataManager, descriptors, "CustomTalk", "SubOption", false,
            static row => ExtractSingle(row.SubOption));
        Add<TopicSelect>(dataManager, descriptors, "TopicSelect", "Name", false,
            static row => ExtractSingle(row.Name));
        Add<SpecialShop>(dataManager, descriptors, "SpecialShop", "Name", false,
            static row => ExtractSingle(row.Name));
        Add<GilShop>(dataManager, descriptors, "GilShop", "Name", false,
            static row => ExtractSingle(row.Name));
        Add<InclusionShopCategory>(dataManager, descriptors, "InclusionShopCategory", "Name", false,
            static row => ExtractSingle(row.Name));
        Add<CollectablesShop>(dataManager, descriptors, "CollectablesShop", "Name", false,
            static row => ExtractSingle(row.Name));
        Add<FccShop>(dataManager, descriptors, "FccShop", "Name", false,
            static row => ExtractSingle(row.Name));
        Add<DisposalShop>(dataManager, descriptors, "DisposalShop", "ShopName", false,
            static row => ExtractSingle(row.ShopName));
        Add<PointMenu>(dataManager, descriptors, "PointMenu", "Unknown0", false,
            static row => ExtractSingle(row.Unknown0));
        Add<PointMenuString>(dataManager, descriptors, "PointMenuString", "Unknown0", false,
            static row => ExtractSingle(row.Unknown0));
        Add<HalloweenNpcSelect>(dataManager, descriptors, "HalloweenNpcSelect", "Description", false,
            static row => ExtractSingle(row.Description));
        Add<ChocoboTaxiStand>(dataManager, descriptors, "ChocoboTaxiStand", "PlaceName", false,
            static row => ExtractSingle(row.PlaceName));

        Add<MKDLore>(dataManager, descriptors, "MKDLore", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<MKDLore>(dataManager, descriptors, "MKDLore", "Description", false,
            static row => ExtractSingle(row.Description));

        Add<ENpcResident>(dataManager, descriptors, "ENpcResident", "Singular", true,
            static row => ExtractSingle(row.Singular));
        Add<ENpcResident>(dataManager, descriptors, "ENpcResident", "Title", true,
            static row => ExtractSingle(row.Title));
        Add<BNpcName>(dataManager, descriptors, "BNpcName", "Singular", true,
            static row => ExtractSingle(row.Singular));
        Add<EObjName>(dataManager, descriptors, "EObjName", "Singular", true,
            static row => ExtractSingle(row.Singular));
        Add<Treasure>(dataManager, descriptors, "Treasure", "Unknown0", true,
            static row => ExtractSingle(row.Unknown0));
        Add<SnipeTalkName>(dataManager, descriptors, "SnipeTalkName", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<Item>(dataManager, descriptors, "Item", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<EventItem>(dataManager, descriptors, "EventItem", "Singular", true,
            static row => ExtractSingle(row.Singular));

        // Entity names referenced by selection options (Aethernet, quests, duties) and Addon
        // <Sheet(...)/> macros. Indexed after NPC/item sheets so existing nameplate and item names
        // keep priority on any collision.
        Add<PlaceName>(dataManager, descriptors, "PlaceName", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<ClassJob>(dataManager, descriptors, "ClassJob", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<ContentFinderCondition>(dataManager, descriptors, "ContentFinderCondition", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<Quest>(dataManager, descriptors, "Quest", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<GrandCompany>(dataManager, descriptors, "GrandCompany", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<FCAuthority>(dataManager, descriptors, "FCAuthority", "Name", true,
            static row => ExtractSingle(row.Name));
        Add<GcArmyExpedition>(dataManager, descriptors, "GcArmyExpedition", "Name", true,
            static row => ExtractSingle(row.Name));

        return descriptors;
    }

    private static void Add<T>(
        IDataManager dataManager,
        List<ISheetDescriptor> descriptors,
        string name,
        string fieldName,
        bool isNameSheet,
        Func<T, IReadOnlyList<IReadOnlyList<string>>> extract,
        Func<T, ReadOnlySeString>? templateSource = null)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        descriptors.Add(new SheetDescriptor<T>(name, fieldName, isNameSheet, sheet, extract, templateSource));
    }

    private static IReadOnlyList<IReadOnlyList<string>> ExtractSingle(ReadOnlySeString value)
    {
        var variants = SeStringVariants.Extract(value);

        foreach (var variant in variants)
        {
            if (!string.IsNullOrEmpty(variant))
                return new IReadOnlyList<string>[] { variants };
        }

        return Array.Empty<IReadOnlyList<string>>();
    }

    // Some Lumina sheets expose a text field as a plain string instead of a SeString.
    private static IReadOnlyList<IReadOnlyList<string>> ExtractSingle(string value)
        => string.IsNullOrEmpty(value)
            ? Array.Empty<IReadOnlyList<string>>()
            : new IReadOnlyList<string>[] { new[] { value } };

    /// <summary>
    /// One slot per value, keeping the index of each even when it is empty, so a row id and slot
    /// still line up with the artifact.
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<string>> ExtractSlots(params ReadOnlySeString[] values)
    {
        var result = new IReadOnlyList<string>[values.Length];

        for (var i = 0; i < values.Length; i++)
            result[i] = SeStringVariants.Extract(values[i]);

        return result;
    }

    private static IReadOnlyList<IReadOnlyList<string>> ExtractCollection(Collection<ReadOnlySeString> values)
    {
        var count = values.Count;
        if (count == 0)
            return Array.Empty<IReadOnlyList<string>>();

        var result = new IReadOnlyList<string>[count];
        var any = false;

        for (var i = 0; i < count; i++)
        {
            var variants = SeStringVariants.Extract(values[i]);
            result[i] = variants;

            foreach (var variant in variants)
            {
                if (!string.IsNullOrEmpty(variant))
                {
                    any = true;
                    break;
                }
            }
        }

        return any ? result : Array.Empty<IReadOnlyList<string>>();
    }
}
