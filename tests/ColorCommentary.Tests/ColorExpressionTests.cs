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
    [InlineData("color(color(black a(0)) blenda(white 50%))", "#80808080")]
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
}
