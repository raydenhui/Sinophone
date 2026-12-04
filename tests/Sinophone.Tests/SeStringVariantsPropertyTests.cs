using System.Text;

using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;

using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// A sheet row with a conditional becomes one key per branch. The examples pin the
/// known shapes; this holds the splitter over generated one-level <c>If</c> values.
/// </summary>
public class SeStringVariantsPropertyTests
{
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 .,!?";

    [Fact]
    public void Extract_ReturnsBothBranches_ForEveryGeneratedValue()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var onTrue = RandomText(random);
            var onFalse = RandomText(random);

            var variants = SeStringVariants.Extract(BuildIf(onTrue, onFalse));

            Assert.Equal(new[] { onTrue, onFalse }, variants);
        }
    }

    private static string RandomText(Random random)
    {
        var length = random.Next(1, 40);
        var builder = new StringBuilder(length);

        for (var i = 0; i < length; i++)
            builder.Append(Alphabet[random.Next(Alphabet.Length)]);

        return builder.ToString();
    }

    /// <summary>
    /// Builds <c>&lt;If(day)&gt;onTrue&lt;Else/&gt;onFalse&lt;/If&gt;</c> by hand. The
    /// test host does not copy the ObjectPool assembly, so SeStringBuilder is not used.
    /// </summary>
    private static ReadOnlySeString BuildIf(string onTrue, string onFalse)
    {
        var body = new List<byte> { 0x01 }; // condition: the integer 0; the splitter ignores it.
        AppendStringExpression(body, onTrue);
        AppendStringExpression(body, onFalse);

        var bytes = new List<byte>
        {
            0x02,
            (byte)MacroCode.If,
            (byte)(body.Count + 1),
        };

        bytes.AddRange(body);
        bytes.Add(0x03);
        return new ReadOnlySeString(bytes.ToArray());
    }

    private static void AppendStringExpression(List<byte> target, string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        target.Add(0xFF);
        target.Add((byte)(utf8.Length + 1));
        target.AddRange(utf8);
    }
}
