using System.Text.RegularExpressions;

namespace Sinophone.Data;

/// <summary>
/// Answers the player conditions used in localized dialogue. Player parameters
/// 52, 53, and 54 are the Grand Company ranks for Maelstrom, Twin Adder, and
/// Immortal Flames. A condition for a company the player is not in must be false;
/// otherwise every company block in the text would render and the name would repeat.
/// </summary>
public static partial class PlayerConditionEvaluator
{
    private const int LimsaParameter = 52;
    private const int GridaniaParameter = 53;
    private const int UldahParameter = 54;

    private static readonly (string Token, uint ExpectedRow)[] GrandCompanyParameters =
    [
        ($"PlayerParameter({LimsaParameter})", 1u),
        ($"PlayerParameter({GridaniaParameter})", 2u),
        ($"PlayerParameter({UldahParameter})", 3u),
    ];

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    public static bool? Evaluate(
        string condition,
        bool isFemale,
        uint grandCompanyRowId,
        int grandCompanyRank)
    {
        var compact = Whitespace().Replace(condition.Trim(), string.Empty);

        if (compact.Contains("PlayerParameter(4)", StringComparison.OrdinalIgnoreCase))
        {
            if (compact.Equals("Equal(PlayerParameter(4),0)", StringComparison.OrdinalIgnoreCase)
                || compact.Equals("Equal(0,PlayerParameter(4))", StringComparison.OrdinalIgnoreCase)
                || compact.Equals("NotEqual(PlayerParameter(4),1)", StringComparison.OrdinalIgnoreCase)
                || compact.Equals("NotEqual(1,PlayerParameter(4))", StringComparison.OrdinalIgnoreCase))
            {
                return !isFemale;
            }

            return isFemale;
        }

        foreach (var (token, expectedRow) in GrandCompanyParameters)
        {
            if (!compact.Contains(token, StringComparison.OrdinalIgnoreCase))
                continue;

            if (compact.Equals(token, StringComparison.OrdinalIgnoreCase))
                return grandCompanyRowId == expectedRow;

            if (!TryParseComparison(compact, token, out var op, out var threshold))
                return null;

            if (grandCompanyRowId != expectedRow)
            {
                // Preserve non-member suppression (e.g. LessThan(PP(53),127) stays false)
                // so unrelated Grand Company branches do not repeat the player's name.
                return op == ComparisonOp.Equal && threshold == 0;
            }

            return op switch
            {
                ComparisonOp.Equal => grandCompanyRank == threshold,
                ComparisonOp.NotEqual => grandCompanyRank != threshold,
                ComparisonOp.GreaterThan => grandCompanyRank > threshold,
                ComparisonOp.GreaterThanOrEqual => grandCompanyRank >= threshold,
                ComparisonOp.LessThan => grandCompanyRank < threshold,
                ComparisonOp.LessThanOrEqual => grandCompanyRank <= threshold,
                _ => null,
            };
        }

        return null;
    }

    private static bool TryParseComparison(
        string compact,
        string token,
        out ComparisonOp op,
        out int threshold)
    {
        op = default;
        threshold = 0;

        var openParen = compact.IndexOf('(');
        if (openParen <= 0 || !compact.EndsWith(')'))
            return false;

        var opName = compact.AsSpan(0, openParen);
        if (!TryParseOperator(opName, out op))
            return false;

        var args = compact.AsSpan(openParen + 1, compact.Length - openParen - 2);
        var comma = args.IndexOf(',');
        if (comma <= 0 || comma != args.LastIndexOf(','))
            return false;

        var left = args[..comma];
        var right = args[(comma + 1)..];

        if (left.Equals(token, StringComparison.OrdinalIgnoreCase))
            return int.TryParse(right, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out threshold);

        if (right.Equals(token, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(left, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out threshold))
        {
            op = op switch
            {
                ComparisonOp.GreaterThan => ComparisonOp.LessThan,
                ComparisonOp.GreaterThanOrEqual => ComparisonOp.LessThanOrEqual,
                ComparisonOp.LessThan => ComparisonOp.GreaterThan,
                ComparisonOp.LessThanOrEqual => ComparisonOp.GreaterThanOrEqual,
                _ => op,
            };
            return true;
        }

        return false;
    }

    private static bool TryParseOperator(ReadOnlySpan<char> name, out ComparisonOp op)
    {
        if (name.Equals("Equal", StringComparison.OrdinalIgnoreCase))
        {
            op = ComparisonOp.Equal;
            return true;
        }

        if (name.Equals("NotEqual", StringComparison.OrdinalIgnoreCase))
        {
            op = ComparisonOp.NotEqual;
            return true;
        }

        if (name.Equals("GreaterThan", StringComparison.OrdinalIgnoreCase))
        {
            op = ComparisonOp.GreaterThan;
            return true;
        }

        if (name.Equals("GreaterThanOrEqual", StringComparison.OrdinalIgnoreCase))
        {
            op = ComparisonOp.GreaterThanOrEqual;
            return true;
        }

        if (name.Equals("LessThan", StringComparison.OrdinalIgnoreCase))
        {
            op = ComparisonOp.LessThan;
            return true;
        }

        if (name.Equals("LessThanOrEqual", StringComparison.OrdinalIgnoreCase))
        {
            op = ComparisonOp.LessThanOrEqual;
            return true;
        }

        op = default;
        return false;
    }

    private enum ComparisonOp
    {
        Equal,
        NotEqual,
        GreaterThan,
        GreaterThanOrEqual,
        LessThan,
        LessThanOrEqual,
    }
}
