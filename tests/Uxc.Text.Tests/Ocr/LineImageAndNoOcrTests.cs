using System.Text;
using Uxc.Text.Lines;
using Uxc.Text.Ocr;
using static Uxc.Text.Tests.Ocr.OcrFixture;

namespace Uxc.Text.Tests.Ocr;

/// <summary>The recognition image of a line, and the <c>--ocr none</c> recognizer (tasks.md T067).</summary>
public sealed class LineImageAndNoOcrTests
{
    [Fact]
    public void Light_text_on_a_dark_button_becomes_dark_ink_on_white()
    {
        // The login button: white caption on #0D6EFD.
        TextLineGeometry caption = Layout(Login).Layout.Lines.Single(l => l.Bounds.X == 616 && l.Bounds.Y == 522);

        LineImage image = LineImage.Of(caption);

        Assert.Equal(255, image.Pixels[0]);
        Assert.True(image.Pixels.ToArray().Count(p => p < 64) > 50, "no dark ink in the caption's image");
    }

    [Fact]
    public void The_image_is_padded_and_upscaled_towards_the_target_x_height()
    {
        TextLineGeometry label = Layout(Login).Layout.Lines.Single(l => l.Bounds.X == 471 && l.Bounds.Y == 327);

        LineImage image = LineImage.Of(label);

        int k = (int)Math.Round(LineImage.TargetXHeight / label.XHeight, MidpointRounding.AwayFromZero);
        Assert.Equal(k, image.Scale);
        Assert.True(image.Width > label.Mask.Width * k && image.Height > label.Mask.Height * k);
        Assert.Equal(label.Mask.Bounds.X, image.ToSourceX((label.Mask.Bounds.X - image.OriginX) * image.Scale));
        Assert.All(Enumerable.Range(0, image.Width), x => Assert.Equal(255, image.Pixels[x]));
    }

    [Fact]
    public void The_image_is_the_same_every_time_and_encodes_as_binary_pgm()
    {
        TextLineGeometry heading = Layout(Desktop).Layout.Lines.Single(l => l.Bounds.X == 40 && l.Bounds.Y == 23);

        byte[] first = LineImage.Of(heading).ToPgm(), second = LineImage.Of(heading).ToPgm();
        LineImage image = LineImage.Of(heading);
        string header = $"P5\n{image.Width} {image.Height}\n255\n";

        Assert.Equal(first, second);
        Assert.Equal(header, Encoding.ASCII.GetString(first, 0, header.Length));
        Assert.Equal(header.Length + (image.Width * image.Height), first.Length);
    }

    [Fact]
    public void Without_ocr_nothing_is_recognised_or_accepted()
    {
        using NoOcrRecognizer none = new();

        OcrResult result = TextRecognition.Recognize(none, Layout(Login).Layout, 0.80);

        Assert.Equal("none", result.Version);
        Assert.Null(result.TraineddataDigest);
        Assert.Equal(Layout(Login).Layout.Lines.Count, result.Lines.Count);
        Assert.All(result.Lines, l =>
        {
            Assert.Equal(string.Empty, l.Text);
            Assert.Equal(0, l.Confidence);
            Assert.Empty(l.Words);
            Assert.False(l.Accepted);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.1)]
    [InlineData(1.01)]
    [InlineData(double.NaN)]
    public void An_acceptance_outside_0_to_1_is_rejected(double acceptance)
    {
        using NoOcrRecognizer none = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => TextRecognition.Recognize(none, Layout(Login).Layout, acceptance));
    }
}
