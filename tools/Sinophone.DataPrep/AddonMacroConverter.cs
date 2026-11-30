using Sinophone.Native;

namespace Sinophone.DataPrep;

/// <summary>
/// Compatibility wrapper for the converter moved to <see cref="NativeMacroText"/>.
/// </summary>
internal static class AddonMacroConverter
{
    public static bool TryConvert(string text, out string macroString)
        => NativeMacroText.TryConvertToLumina(text, out macroString);
}
