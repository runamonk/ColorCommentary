using ColorCommentary.Core;

namespace ColorCommentary.Tests;

public class ColorExpressionTests
{
    private static readonly Dictionary<string, string> Vars = new()
    {
        ["blue"] = "#0000ff",
        ["dim"] = "l(- 10%)",
        ["mix"] = "blend(white 50%)",
        ["loop"] = "var(loop)",
    };

    private static string Hex(string expression) => ColorExpression.Evaluate(expression, n => Vars.GetValueOrDefault(n)).ToHex();

    [Theory]
    [InlineData("#f00", "#FF0000")]
    [InlineData("#f008", "#FF000088")]
    [InlineData("#123456", "#123456")]
    [InlineData("#12345680", "#12345680")]
    [InlineData("white", "#FFFFFF")]
    [InlineData("grey", "#808080")]
    [InlineData("transparent", "#00000000")]
    [InlineData("rgb(255, 128, 0)", "#FF8000")]
    [InlineData("rgba(0, 0, 0, 0.5)", "#00000080")]
    [InlineData("rgb(100%, 0%, 0%)", "#FF0000")]
    [InlineData("hsl(0, 100%, 50%)", "#FF0000")]
    [InlineData("hsl(120deg 100% 25%)", "#008000")]
    [InlineData("hsla(240, 100%, 50%, 0.5)", "#0000FF80")]
    [InlineData("hwb(0, 0%, 0%)", "#FF0000")]
    [InlineData("hwb(0, 50%, 50%)", "#808080")]
    public void PlainColors(string expression, string expected) => Assert.Equal(expected, Hex(expression));

    [Theory]
    [InlineData("var(blue)", "#0000FF")]
    [InlineData("color(var(blue) a(0.5))", "#0000FF80")]
    [InlineData("color(white a(0.5) a(- 10%))", "#FFFFFF66")]
    [InlineData("color(white a(0.5) a(* 50%))", "#FFFFFF40")]
    [InlineData("color(hsl(0, 100%, 50%) l(25%))", "#800000")]
    [InlineData("color(hsl(0, 100%, 50%) l(+ 25%))", "#FF8080")]
    [InlineData("color(hsl(0, 100%, 50%) s(0%))", "#808080")]
    [InlineData("color(hsl(0, 100%, 50%) s(* 50%))", "#BF4040")]
    // The percentage is how much of the base color is kept.
    [InlineData("color(black blend(white 75%))", "#404040")]
    [InlineData("color(color(black a(0.5)) blend(white 50%))", "#80808080")]
    [InlineData("color(color(black a(0)) blenda(white 50%))", "#FFFFFF80")]
    // Variables can hold half an expression.
    [InlineData("color(hsl(0, 100%, 50%) var(dim))", "#CC0000")]
    [InlineData("color(black var(mix))", "#808080")]
    // A stray closing bracket at the end is overlooked, as Sublime does.
    [InlineData("color(white a(0.5)))", "#FFFFFF80")]
    public void Adjusted(string expression, string expected) => Assert.Equal(expected, Hex(expression));

    [Fact]
    public void MinContrastMovesLightnessUntilItReadsAgainstTheBackground()
    {
        var gray = ColorExpression.Evaluate("color(#777 min-contrast(#666 4.5))", _ => null);
        Assert.True(Rgba.Contrast(gray, ColorExpression.Evaluate("#666", _ => null)) >= 4.5);
        // Already enough: left alone.
        Assert.Equal("#FFFFFF", Hex("color(white min-contrast(black 4.5))"));
    }

    [Theory]
    [InlineData("var(missing)", "There's no variable called missing.")]
    [InlineData("var(loop)", "loop refers to itself.")]
    [InlineData("nonsense", "nonsense isn't a color name.")]
    [InlineData("#12", "#12 isn't a hex color.")]
    [InlineData("l(- 5%)", "l() isn't a color function.")]
    [InlineData("color(white wobble(3))", "wobble() isn't an adjuster.")]
    public void ProblemsSayWhy(string expression, string message)
    {
        Assert.False(ColorExpression.TryEvaluate(expression, n => Vars.GetValueOrDefault(n), out _, out var error));
        Assert.Equal(message, error);
    }

    [Fact]
    public void HslRoundTrips()
    {
        var color = new Rgba(51, 102, 153);
        var (h, s, l) = color.ToHsl();
        Assert.Equal("#336699", Rgba.FromHsl(h, s, l).ToHex());
    }

    [Fact]
    public void BlendingFollowsTheSpec()
    {
        // Exactly opposite hues go clockwise: yellow and blue meet at green.
        Assert.Equal(150, Math.Round(ColorExpression.Evaluate("color(yellow blend(blue 50% hsl))", _ => null).ToHsl().H));
        // White has no hue, so blue keeps its own.
        Assert.Equal(240, Math.Round(ColorExpression.Evaluate("color(blue blend(white 50% hsl))", _ => null).ToHsl().H));
        // A clear color adds nothing to blenda's mix.
        Assert.Equal("#0000FF80", Hex("color(rgba(255, 0, 0, 0) blenda(blue 50%))"));
    }

    [Fact]
    public void APlainNumberIsAFraction()
    {
        Assert.Equal(0.9, ColorExpression.Evaluate("color(red l(0.9))", _ => null).ToHsl().L, 2);
        Assert.Equal(0.6, ColorExpression.Evaluate("color(hsl(0, 100%, 30%) l(* 2))", _ => null).ToHsl().L, 2);
    }

    [Fact]
    public void RunawayExpressionsStopWithAReason()
    {
        var doubling = new Dictionary<string, string> { ["v20"] = "red" };
        for (var i = 0; i < 20; i++) doubling["v" + i] = $"color(var(v{i + 1}) blend(var(v{i + 1}) 50%))";
        Assert.False(ColorExpression.TryEvaluate("var(v0)", n => doubling.GetValueOrDefault(n), out _, out var error));
        Assert.Contains("too long", error);
        var nested = string.Concat(Enumerable.Repeat("color(", 5000)) + "red";
        Assert.False(ColorExpression.TryEvaluate(nested, _ => null, out _, out error));
        Assert.Contains("nested too deeply", error);
    }

    [Fact]
    public void MinContrastStopsAsSoonAsItReads()
    {
        var background = ColorExpression.Evaluate("#222", _ => null);
        var moved = ColorExpression.Evaluate("color(#336699 min-contrast(#222 4.5))", _ => null);
        Assert.InRange(Rgba.Contrast(moved, background), 4.5, 4.6);
    }
}
