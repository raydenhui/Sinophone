namespace Sinophone.Data;

/// <summary>Shared language, variant, and ASCII helpers used across Data and NativeUi.</summary>
internal static class TextLanguageHelpers
{
    public static string ClientLanguageSuffix(ClientLanguage language)
        => language switch
        {
            ClientLanguage.Japanese => "ja",
            ClientLanguage.German => "de",
            ClientLanguage.French => "fr",
            _ => "en",
        };

    public static ChineseVariant OppositeVariant(ChineseVariant variant)
        => variant == ChineseVariant.Traditional
            ? ChineseVariant.Simplified
            : ChineseVariant.Traditional;

    public static string RawLanguageSuffix(ChineseVariant variant)
        => variant == ChineseVariant.Traditional ? "tc" : "chs";

    public static ChineseConversion FallbackConversionFor(ChineseVariant primaryVariant)
        => primaryVariant == ChineseVariant.Traditional
            ? ChineseConversion.SimplifiedToTraditional
            : ChineseConversion.TraditionalToSimplified;

    public static ChineseConversion EffectiveConversion(
        bool fromFallback,
        ChineseConversion fallbackConversion,
        ChineseConversion outputConversion)
    {
        if (!fromFallback)
            return outputConversion;
        if (outputConversion == ChineseConversion.None)
            return fallbackConversion;
        if (fallbackConversion == ChineseConversion.None)
            return outputConversion;
        if (fallbackConversion == outputConversion)
            return outputConversion;

        return ChineseConversion.None;
    }

    public static ChineseConversion EffectiveFallbackConversion(
        ChineseVariant primaryVariant,
        ChineseConversion outputConversion)
        => EffectiveConversion(
            fromFallback: true,
            FallbackConversionFor(primaryVariant),
            outputConversion);

    public static bool IsAsciiDigits(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
            return false;

        for (var i = 0; i < span.Length; i++)
        {
            if (span[i] is < '0' or > '9')
                return false;
        }

        return true;
    }
}
