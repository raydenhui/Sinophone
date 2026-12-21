using System.Globalization;
using System.Text;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Text.ReadOnly;
using Sinophone.Native;

namespace Sinophone.Data;

/// <summary>
/// Builds a <see cref="TranslationArtifact"/> directly from an installed ixion
/// raw EXD archive (<see cref="NativeRawPageSource"/>) paired with the live
/// client's <c>GameData</c> script EXD files.
/// </summary>
public static class RawExdTranslationLoader
{
    private static readonly string[] QuestSkippedMarkers =
        ["_SEQ_", "_TODO_", "_DUMMYTODO_", "_SAYTODO_", "_QIB_TODO"];

    internal readonly record struct RawFieldSpec(string FieldName, int[] StringSlots);

    internal readonly record struct RawSheetSpec(string SheetName, RawFieldSpec[] Fields, bool IsAddon = false);

    /// <summary>
    /// Maps each sheet and field in <see cref="SheetCatalog"/> to its 0-based
    /// <see cref="ExhSchema.StringColumns"/> indices in the binary EXH schema.
    /// </summary>
    internal static readonly RawSheetSpec[] SheetSpecs =
    [
        new("DefaultTalk", [new("Text", [0, 1, 2])]),
        new("Warp", [new("Name", [0]), new("Question", [1])]),
        new("Balloon", [new("Dialogue", [0])]),
        new("NpcYell", [new("Text", [0])]),
        new("InstanceContentTextData", [new("Text", [0])]),
        new("ContentTalk", [new("Text", [0])]),
        new("SnipeTalk", [new("Text", [0, 1, 2])]),
        new("GuildleveAssignmentTalk", [new("Talk", [0, 1, 2, 3, 4, 5, 6, 7])]),
        new("CraftLeveTalk", [new("Talk", [0, 1, 2, 3, 4, 5])]),
        new("GoldSaucerTextData", [new("Text", [0])]),
        new("CSBonusTextData", [new("Text", [0])]),
        new("RideShootingTextData", [new("String", [0])]),
        new("QuickChatTransient", [new("Text", [0])]),
        new("PublicContentTextData", [new("TextData", [0])]),
        new("PartyContentTextData", [new("Data", [0])]),
        new("GimmickTalk", [new("Message", [0])]),
        new("GimmickBill", [new("Text", [0])]),
        new("GimmickYesNo", [new("Message", [0]), new("YesButton", [1]), new("NoButton", [2])]),
        new("GoldSaucerTalk", [new("Message", [0]), new("ChoicesText", [1, 2, 3, 4, 5, 6, 7, 8, 9, 10])]),
        new("MassivePcContentTextData", [new("Text", [0])]),
        new("WKSMissionText", [new("Text", [0])]),
        new("WKSText", [new("Text", [0])]),
        new("WKSEmergencyInfoText", [new("Text", [0])]),
        new("HWDDevLevelWebText", [new("Unknown0", [0]), new("Unknown1", [1])]),
        new("InclusionShopWelcomText", [new("Unknown0", [0])]),
        new("AnimaWeapon5SpiritTalkParam", [new("Prologue", [0]), new("Epilogue", [1])]),
        new("AnimaWeaponFUITalkParam", [new("Prologue", [0]), new("Epilogue", [1])]),
        new("FateEvent", [new("Text", [0, 1, 2, 3, 4, 5, 6, 7])]),
        new("Addon", [new("Text", [0])], IsAddon: true),
        new("WarpLogic", [new("Question", [11]), new("ResponseYes", [12]), new("ResponseNo", [13])]),
        new("CustomTalk", [new("MainOption", [31]), new("SubOption", [32])]),
        new("TopicSelect", [new("Name", [0])]),
        new("SpecialShop", [new("Name", [0])]),
        new("GilShop", [new("Name", [0])]),
        new("InclusionShopCategory", [new("Name", [0])]),
        new("CollectablesShop", [new("Name", [0])]),
        new("FccShop", [new("Name", [0])]),
        new("DisposalShop", [new("ShopName", [0])]),
        new("PointMenu", [new("Unknown0", [0])]),
        new("PointMenuString", [new("Unknown0", [0])]),
        new("HalloweenNpcSelect", [new("Description", [0])]),
        new("ChocoboTaxiStand", [new("PlaceName", [0])]),
        new("MKDLore", [new("Name", [0]), new("Description", [1])]),
        new("ENpcResident", [new("Singular", [0]), new("Title", [2])]),
        new("BNpcName", [new("Singular", [0])]),
        new("EObjName", [new("Singular", [0])]),
        new("Treasure", [new("Unknown0", [0])]),
        new("SnipeTalkName", [new("Name", [0])]),
        new("Item", [new("Name", [3])]),
        new("EventItem", [new("Singular", [0])]),
        new("PlaceName", [new("Name", [0])]),
        new("ClassJob", [new("Name", [0])]),
        new("ContentFinderCondition", [new("Name", [1])]),
        new("Quest", [new("Name", [0])]),
        new("GrandCompany", [new("Name", [0])]),
        new("FCAuthority", [new("Name", [0])]),
        new("GcArmyExpedition", [new("Name", [0])]),
    ];

    public static ParsedArtifacts? LoadFromDirectories(
        string? primarySqPackDir,
        string? fallbackSqPackDir,
        ChineseVariant variant,
        bool useFallbackVariant,
        IDataManager dataManager,
        string primaryVersion,
        string fallbackVersion,
        IPluginLog? log = null)
    {
        var primarySuffix = variant == ChineseVariant.Traditional ? "tc" : "chs";
        var fallbackSuffix = variant == ChineseVariant.Traditional ? "chs" : "tc";

        using var primary = OpenRawSource(primarySqPackDir, primarySuffix);
        using var fallback = useFallbackVariant ? OpenRawSource(fallbackSqPackDir, fallbackSuffix) : null;

        return LoadFromRawSources(
            primary,
            fallback,
            variant,
            useFallbackVariant,
            dataManager,
            primaryVersion,
            fallbackVersion,
            log);
    }

    public static ParsedArtifacts? LoadFromRawSources(
        NativeRawPageSource? primary,
        NativeRawPageSource? fallback,
        ChineseVariant variant,
        bool useFallbackVariant,
        IDataManager dataManager,
        string primaryVersion,
        string fallbackVersion,
        IPluginLog? log = null)
    {
        if (primary is null && (!useFallbackVariant || fallback is null))
            return null;

        var clientLanguageSuffix = ClientLanguageSuffix(dataManager.Language);
        byte[]? ReadClientFile(string path) => dataManager.GameData.GetFile(path)?.Data;

        var primaryTag = variant == ChineseVariant.Traditional ? "TC" : "CN";
        var fallbackTag = variant == ChineseVariant.Traditional ? "CN" : "TC";

        var primaryArtifact = primary is not null
            ? BuildArtifact(primary, ReadClientFile, clientLanguageSuffix, primaryTag, primaryVersion, log)
            : null;

        var fallbackArtifact = useFallbackVariant && fallback is not null
            ? BuildArtifact(fallback, ReadClientFile, clientLanguageSuffix, fallbackTag, fallbackVersion, log)
            : null;

        if (primaryArtifact is null && fallbackArtifact is null)
            return null;

        return new ParsedArtifacts(variant, primaryArtifact, fallbackArtifact);
    }

    public static TranslationArtifact BuildArtifact(
        NativeRawPageSource rawSource,
        Func<string, byte[]?> readClientFile,
        string clientLanguageSuffix,
        string languageTag,
        string version,
        IPluginLog? log = null)
        => BuildArtifact(
            rawSource.ListSheets(),
            rawSource.ReadSheetStrings,
            readClientFile,
            clientLanguageSuffix,
            languageTag,
            version,
            log);

    internal static TranslationArtifact BuildArtifact(
        IReadOnlyList<string> sheets,
        Func<string, Dictionary<uint, byte[][]>?> readLocalizedSheet,
        Func<string, byte[]?> readClientFile,
        string clientLanguageSuffix,
        string languageTag,
        string version,
        IPluginLog? log = null)
    {
        var artifact = new TranslationArtifact
        {
            Language = languageTag,
            GameVersion = version,
            GeneratedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
        };

        LoadConfiguredSheets(readLocalizedSheet, artifact);
        LoadScriptSheets(sheets, readLocalizedSheet, readClientFile, clientLanguageSuffix, artifact, log);
        return artifact;
    }

    private static void LoadConfiguredSheets(
        Func<string, Dictionary<uint, byte[][]>?> readLocalizedSheet,
        TranslationArtifact artifact)
    {
        foreach (var spec in SheetSpecs)
        {
            var rows = readLocalizedSheet(spec.SheetName);
            if (rows is null || rows.Count == 0)
                continue;

            var sheetDict = new Dictionary<string, Dictionary<string, string[]>>(rows.Count, StringComparer.Ordinal);
            foreach (var (rowId, cells) in rows)
            {
                var rowKey = rowId.ToString(CultureInfo.InvariantCulture);
                Dictionary<string, string[]>? fieldDict = null;

                foreach (var field in spec.Fields)
                {
                    var values = new string[field.StringSlots.Length];
                    var hasNonEmpty = false;

                    for (var i = 0; i < field.StringSlots.Length; i++)
                    {
                        var slot = field.StringSlots[i];
                        if ((uint)slot >= (uint)cells.Length)
                        {
                            values[i] = string.Empty;
                            continue;
                        }

                        var rawBytes = cells[slot];
                        var text = SeStringTextConverter.ToStoreText(rawBytes);
                        values[i] = text;
                        if (text.Length > 0)
                            hasNonEmpty = true;

                        if (spec.IsAddon && i == 0)
                        {
                            var macroTemplate = SeStringTextConverter.ToAddonMacroTemplate(rawBytes);
                            if (macroTemplate is not null)
                                artifact.AddonTemplates[rowKey] = macroTemplate;
                        }
                    }

                    if (!hasNonEmpty)
                        continue;

                    fieldDict ??= new Dictionary<string, string[]>(spec.Fields.Length, StringComparer.Ordinal);
                    fieldDict[field.FieldName] = values;
                }

                if (fieldDict is not null)
                    sheetDict[rowKey] = fieldDict;
            }

            if (sheetDict.Count > 0)
                artifact.Sheets[spec.SheetName] = sheetDict;
        }
    }

    private static void LoadScriptSheets(
        IReadOnlyList<string> sheets,
        Func<string, Dictionary<uint, byte[][]>?> readLocalizedSheet,
        Func<string, byte[]?> readClientFile,
        string clientLanguageSuffix,
        TranslationArtifact artifact,
        IPluginLog? log)
    {
        foreach (var sheet in sheets)
        {
            if (!NativeSheetCatalog.IsScriptSheet(sheet))
                continue;

            var localizedRows = readLocalizedSheet(sheet);
            if (localizedRows is null || localizedRows.Count == 0)
                continue;

            var clientRows = ReadClientScriptSheet(sheet, readClientFile, clientLanguageSuffix);
            if (clientRows.ByKey.Count == 0 && clientRows.ByRowId.Count == 0)
                continue;

            var isQuestSheet = IsQuestSheet(sheet);
            var localizedKeys = new HashSet<string>(localizedRows.Count, StringComparer.Ordinal);
            foreach (var localizedCells in localizedRows.Values)
            {
                if (localizedCells.Length < 2 || localizedCells[0].Length == 0)
                    continue;

                var candidateKey = Encoding.UTF8.GetString(localizedCells[0]);
                if (!string.IsNullOrWhiteSpace(candidateKey))
                    localizedKeys.Add(candidateKey);
            }

            foreach (var (rowId, cells) in localizedRows)
            {
                if (cells.Length < 2)
                    continue;

                var scriptKey = Encoding.UTF8.GetString(cells[0]);
                if (string.IsNullOrWhiteSpace(scriptKey))
                    continue;

                if (isQuestSheet && IsQuestSkippedKey(scriptKey))
                    continue;

                var localizedText = SeStringTextConverter.ToStoreText(cells[1]);
                if (string.IsNullOrWhiteSpace(localizedText))
                    continue;

                if (!TryFindClientRow(clientRows, localizedKeys, scriptKey, rowId, out var clientRow))
                    continue;

                var clientBytes = clientRow.Bytes;
                var clientSeString = new ReadOnlySeString(clientBytes);
                var variants = SeStringVariants.Extract(clientSeString);
                if (variants.Count == 0 || string.IsNullOrWhiteSpace(variants[0]))
                    continue;

                var template = ScriptTextTemplate.Build(new ReadOnlySeStringSpan(clientBytes));
                string? storedTemplate = template.Contains(ScriptTextTemplate.Wildcard)
                    && ScriptTextTemplate.CanIdentify(template)
                    ? template
                    : null;

                var entry = new ScriptEntry
                {
                    Sheet = sheet,
                    RowId = clientRow.RowId,
                    English = variants[0],
                    EnglishVariants = variants.Count > 1 ? [.. variants] : null,
                    Template = storedTemplate,
                    Text = localizedText,
                };

                artifact.Scripts.TryAdd(scriptKey, entry);
            }
        }

        log?.Debug(
            "Loaded {SheetCount:N0} sheets and {ScriptCount:N0} script entries from {Language} raw EXDs.",
            artifact.Sheets.Count,
            artifact.Scripts.Count,
            artifact.Language);
    }

    private readonly record struct ClientScriptRow(uint RowId, string ScriptKey, byte[] Bytes);

    private readonly record struct ClientScriptRows(
        Dictionary<string, ClientScriptRow> ByKey,
        Dictionary<uint, ClientScriptRow> ByRowId);

    private static ClientScriptRows ReadClientScriptSheet(
        string sheet,
        Func<string, byte[]?> readClientFile,
        string clientLanguageSuffix)
    {
        var byKey = new Dictionary<string, ClientScriptRow>(StringComparer.Ordinal);
        var byRowId = new Dictionary<uint, ClientScriptRow>();

        var exhBytes = readClientFile($"exd/{sheet}.exh");
        if (exhBytes is null)
            return new ClientScriptRows(byKey, byRowId);

        ExhSchema schema;
        try
        {
            schema = ExhSchema.Parse(exhBytes);
        }
        catch (NativeFormatException)
        {
            return new ClientScriptRows(byKey, byRowId);
        }

        if (schema.StringColumns.Length < 2)
            return new ClientScriptRows(byKey, byRowId);

        var suffix = schema.IsLanguageAgnostic ? string.Empty : $"_{clientLanguageSuffix}";
        var keyOffset = schema.StringColumns[0].Offset;
        var textOffset = schema.StringColumns[1].Offset;

        foreach (var page in schema.Pages)
        {
            var exdBytes = readClientFile($"exd/{sheet}_{page.StartId}{suffix}.exd");
            if (exdBytes is null)
                continue;

            ExdFile exd;
            try
            {
                exd = ExdFile.Parse(exdBytes);
            }
            catch (NativeFormatException)
            {
                continue;
            }

            foreach (var row in exd.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                    continue;

                var keyBytes = ReadStringPoolCell(row.Payload, schema.FixedSize, keyOffset);
                var textBytes = ReadStringPoolCell(row.Payload, schema.FixedSize, textOffset);
                if (textBytes.Length == 0)
                    continue;

                var clientKey = keyBytes.Length > 0 ? Encoding.UTF8.GetString(keyBytes) : string.Empty;
                var clientRow = new ClientScriptRow(row.Key, clientKey, textBytes);
                byRowId[row.Key] = clientRow;
                if (clientKey.Length > 0)
                    byKey.TryAdd(clientKey, clientRow);
            }
        }

        return new ClientScriptRows(byKey, byRowId);
    }

    private static bool TryFindClientRow(
        ClientScriptRows clientRows,
        HashSet<string> localizedKeys,
        string scriptKey,
        uint localizedRowId,
        out ClientScriptRow clientRow)
    {
        if (clientRows.ByKey.TryGetValue(scriptKey, out clientRow))
            return true;

        // Allow row-id fallback only when the live row's key does not belong to another row in
        // this localized sheet, preventing deleted cross-patch keys from hijacking shifted rows.
        if (clientRows.ByRowId.TryGetValue(localizedRowId, out var byId)
            && (byId.ScriptKey.Length == 0 || !localizedKeys.Contains(byId.ScriptKey)))
        {
            clientRow = byId;
            return true;
        }

        clientRow = default;
        return false;
    }

    private static byte[] ReadStringPoolCell(byte[] payload, int fixedSize, int cellOffset)
    {
        if (cellOffset + 4 > fixedSize || fixedSize > payload.Length)
            return [];

        var relativeOffset = (payload[cellOffset] << 24)
            | (payload[cellOffset + 1] << 16)
            | (payload[cellOffset + 2] << 8)
            | payload[cellOffset + 3];

        var start = fixedSize + relativeOffset;
        if ((uint)start >= (uint)payload.Length)
            return [];

        var end = Array.IndexOf(payload, (byte)0, start);
        if (end < 0)
            end = payload.Length;

        return payload[start..end];
    }

    private static NativeRawPageSource? OpenRawSource(string? sqpackDir, string suffix)
    {
        if (string.IsNullOrEmpty(sqpackDir) || !Directory.Exists(sqpackDir))
            return null;

        try
        {
            return new NativeRawPageSource(sqpackDir, suffix);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsQuestSheet(string sheet)
        => sheet.StartsWith("quest/", StringComparison.OrdinalIgnoreCase);

    private static bool IsQuestSkippedKey(string key)
    {
        foreach (var marker in QuestSkippedMarkers)
        {
            if (key.Contains(marker, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string ClientLanguageSuffix(ClientLanguage language)
        => language switch
        {
            ClientLanguage.Japanese => "ja",
            ClientLanguage.German => "de",
            ClientLanguage.French => "fr",
            _ => "en",
        };
}
