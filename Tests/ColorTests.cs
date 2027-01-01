using System.Drawing;
using System.Globalization;
using Xunit;

namespace Slg;

public class ColorTests
{
    private static Color Run(string source) => (Color)Script.Compile(source).Run();
    private static double Angle(Oklab c) => Math.Atan2(c.B, c.A);

    [Fact]
    public void EveryColorSurvivesOklab()
    {
        for (int r = 0; r < 256; r += 3)
            for (int g = 0; g < 256; g += 3)
                for (int b = 0; b < 256; b += 3)
                {
                    var color = Color.FromArgb(r ^ g, r, g, b);
                    if (Oklab.From(color).ToColor() != color) Assert.Equal(color, Oklab.From(color).ToColor());
                }
    }

    // Values from the description of the color space.
    [Theory]
    [InlineData(255, 255, 255, 1, 0, 0)]
    [InlineData(255, 0, 0, 0.627955, 0.224863, 0.125846)]
    [InlineData(0, 255, 0, 0.866440, -0.233888, 0.179498)]
    [InlineData(0, 0, 255, 0.452014, -0.032457, -0.311528)]
    public void OklabMatchesItsDefinition(int r, int g, int b, double light, double green, double blue)
    {
        var c = Oklab.From(Color.FromArgb(r, g, b));
        Assert.Equal(light, c.L, 1e-5);
        Assert.Equal(green, c.A, 1e-5);
        Assert.Equal(blue, c.B, 1e-5);
    }

    [Fact]
    public void ColorsNoScreenCanShowKeepHueAndLightness()
    {
        for (int degrees = 0; degrees < 360; degrees += 5)
        {
            var strong = Oklab.From(Run($"oklch(0.7, 1, {degrees}deg)"));
            Assert.Equal(0.7, strong.L, 0.006);
            Assert.InRange(Math.Cos(Angle(strong) - degrees * Math.PI / 180), 0.999, 1);
            Assert.True(Math.Sqrt(strong.A * strong.A + strong.B * strong.B) > 0.1);
        }
    }

    [Fact]
    public void BlendsNeverJump()
    {
        var blend = ((object[])Script.Compile("lerp(rgb(0, 0, 255), rgb(255, 255, 0), linspace(0, 1, 2001))").Run()).Cast<Color>().ToArray();
        for (int i = 1; i < blend.Length; i++)
        {
            Color a = blend[i - 1], b = blend[i];
            Assert.InRange(Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B))), 0, 8);
        }
    }

    [Fact]
    public void HslAgreesWithItsMembers()
    {
        for (int r = 0; r < 256; r += 15)
            for (int g = 0; g < 256; g += 15)
                for (int b = 0; b < 256; b += 15)
                {
                    string rgb = $"rgb({r}, {g}, {b})";
                    Assert.Equal(Run(rgb), Run($"c = {rgb}; hsl(c.hue, c.saturation, c.lightness)"));
                }
    }

    [Theory]
    [InlineData("hsv(0, 1, 1)", 0xFF0000)]
    [InlineData("hsv(60deg, 1, 0.5)", 0x808000)]
    [InlineData("hsv(200deg, 0, 0.2)", 0x333333)]
    [InlineData("hsv(-120deg, 0.5, 1)", 0x8080FF)]
    public void HsvMatchesKnownColors(string source, int rgb) => Assert.Equal(rgb, Run(source).ToArgb() & 0xFFFFFF);

    // Every 16th row of the tables that matplotlib 3.8 publishes, between the stops kept here, and both ends.
    [Theory]
    [InlineData("viridis", "440154 470d60 482374 453781 3e4989 375b8d 2f6b8e 297a8e 23898e 1f988b 22a785 32b67a 4ec36b 70cf57 98d83e c2df23 ece51b fde725")]
    [InlineData("magma", "000004 030312 130d34 29115a 440f76 5d177f 762181 902a81 aa337d c43c75 dc4869 ef5d5e f9795d fd9869 feb67c fed395 fcf0b2 fcfdbf")]
    [InlineData("inferno", "000004 040312 150b37 2f0a5b 4a0c6b 64156e 7d1e6d 972766 b0315b c73e4c db503b eb6628 f68013 fb9d07 fbbc21 f5db4c f3f68a fcffa4")]
    [InlineData("plasma", "0d0887 220690 3f049c 5901a5 7201a8 8a09a5 a01a9c b32c8e c43e7f d35171 e06363 eb7655 f58b47 fba139 feb82c fcd225 f4ed27 f0f921")]
    [InlineData("cividis", "00224e 00285b 053371 273e6e 3b496c 4b546c 5a5f6e 686a71 767676 848279 938e78 a39a74 b4a76f c4b468 d5c25e e7d150 f9e03a fee838")]
    [InlineData("turbo", "30123b 392a73 4456c7 4680f6 37a8fa 1ccdd8 1fe9af 4ef97d 8bff4b b9f635 dfdf37 f8be39 fe962b f46617 df3f08 be2102 920b01 7a0403")]
    [InlineData("coolwarm", "3b4cc0 445acc 5875e1 6c8ff1 82a6fb 98b9ff aec9fc c3d5f4 d5dbe5 e5d8d1 f1ccb8 f7ba9f f6a586 f08b6e e46e56 d44e41 be242e b40426")]
    public void ColormapsMatchThePublishedTables(string name, string published)
    {
        var rows = published.Split(' ').Select(hex => Color.FromArgb(int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture))).ToArray();
        int worst = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            double t = i == 0 ? 0 : i == rows.Length - 1 ? 1 : (16 * i - 8) / 255d;
            var c = Colormaps.At(t, name);
            worst = new[] { worst, Math.Abs(c.R - rows[i].R), Math.Abs(c.G - rows[i].G), Math.Abs(c.B - rows[i].B) }.Max();
        }
        Assert.InRange(worst, 0, name == "cividis" ? 6 : 3);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(12)]
    public void PaletteColorsAreEquallyLightAndDistinct(int count)
    {
        var colors = ((object[])Script.Compile($"palette({count})").Run()).Select(c => Oklab.From((Color)c)).ToArray();
        Assert.Equal(count, colors.Length);
        Assert.InRange(colors.Max(c => c.L) - colors.Min(c => c.L), 0, 0.006);
        for (int i = 0; i < count; i++)
            for (int j = 0; j < i; j++)
                // 0.02 is the smallest difference people notice.
                Assert.True(Math.Sqrt(Math.Pow(colors[i].A - colors[j].A, 2) + Math.Pow(colors[i].B - colors[j].B, 2)) > 0.04);
    }
}
