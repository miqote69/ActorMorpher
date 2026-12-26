using System.Linq;
using System.Numerics;
using ActorMorpher.Customization;
using Xunit;

namespace ActorMorpher.Tests;

public sealed class CustomizeHexTests
{
    [Theory]
    [InlineData(" \t#FF000a\r\n", 255, 0, 10, "#FF000A")]
    [InlineData("C3b720", 195, 183, 32, "#C3B720")]
    [InlineData("#000000", 0, 0, 0, "#000000")]
    [InlineData("ffffff", 255, 255, 255, "#FFFFFF")]
    public void HexIsAppliedInRgbOrderAndCopiedAsSixUppercaseDigits(string input, int r, int g, int b, string output)
    {
        Assert.True(CustomizeEditor.TryParseHex(input, out var value));
        Assert.Equal(new Vector3(r, g, b) / 255f, value);
        Assert.Equal(output, CustomizeEditor.FormatHex(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#BEEF")]
    [InlineData("ABCDEF01")]
    [InlineData("##ABCDEF")]
    [InlineData("#ABCDEF00")]
    [InlineData("#00ＡＢ１Ｆ")]
    [InlineData("12345Z")]
    [InlineData("ff00\r\n22")]
    [InlineData("#0011 22")]
    [InlineData("#12345\0")]
    public void RejectsMalformedOrMultilineInput(string? input)
        => Assert.False(CustomizeEditor.TryParseHex(input, out _));

    [Fact]
    public void ALongPasteCannotApplyAValidPrefix()
        => Assert.False(CustomizeEditor.TryParseHex("#123456" + new string(' ', 2048) + "00", out _));

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void PaletteCoversEveryByteOnceAndKeepsShadesVertical(int columns)
    {
        var ids = Enumerable.Range(0, 256).Select(cell => CustomizeEditor.PaletteOffset(cell, columns)).ToArray();
        Assert.Equal(Enumerable.Range(0, 256), ids.Order());
        Assert.Equal(8, ids[1]);
        Assert.Equal(1, ids[columns]);
        Assert.Equal(255, ids[^1]);
    }
}
