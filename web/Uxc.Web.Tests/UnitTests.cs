using System.Buffers.Binary;
using Microsoft.Extensions.Options;
using Uxc.Web.Controllers;
using Uxc.Web.Models;
using Uxc.Web.Services;

namespace Uxc.Web.Tests;

public sealed class UploadValidatorTests
{
    private static UploadValidator Validator(ConversionOptions? o = null) => new(Options.Create(o ?? new ConversionOptions()));

    private static UploadCheck Check(string name, byte[] bytes, ConversionOptions? o = null)
    {
        using MemoryStream s = new(bytes);
        return Validator(o).Check(name, bytes.Length, s);
    }

    [Fact]
    public void Accepts_png_and_reads_its_size()
    {
        UploadCheck c = Check("design.PNG", Images.Png(800, 600));
        Assert.True(c.Accepted, c.Error);
        Assert.Equal(new ImageCheck(".png", 800, 600), c.Image);
    }

    [Theory]
    [InlineData("shot.jpg")]
    [InlineData("shot.jpeg")]
    public void Accepts_jpeg_past_an_exif_segment(string name)
    {
        UploadCheck c = Check(name, Images.Jpeg(1440, 900, exifBytes: 30_000));
        Assert.True(c.Accepted, c.Error);
        Assert.Equal(new ImageCheck(".jpg", 1440, 900), c.Image);
    }

    [Fact]
    public void Refuses_other_extensions_even_with_image_bytes() =>
        Assert.Contains("Only PNG and JPEG", Check("design.gif", Images.Png(10, 10)).Error, StringComparison.Ordinal);

    [Fact]
    public void Refuses_bytes_that_are_not_an_image() =>
        Assert.Contains("not a valid PNG or JPEG", Check("design.png", "<script>alert(1)</script>"u8.ToArray()).Error, StringComparison.Ordinal);

    [Fact]
    public void Refuses_a_jpeg_named_png() =>
        Assert.Contains("do not match", Check("design.png", Images.Jpeg(10, 10)).Error, StringComparison.Ordinal);

    [Fact]
    public void Refuses_an_image_over_the_pixel_limits() =>
        Assert.Contains("largest accepted", Check("big.png", Images.Png(5000, 1000)).Error, StringComparison.Ordinal);

    [Fact]
    public void Refuses_a_file_over_the_byte_limit() =>
        Assert.Contains("larger than", Check("a.png", Images.Png(10, 10), new ConversionOptions { MaxUploadBytes = 8 }).Error, StringComparison.Ordinal);
}

public sealed class RazorpaySignatureTests
{
    [Fact]
    public void Payment_signature_is_hmac_of_order_and_payment()
    {
        string signature = RazorpaySignature.Compute("order_ABC|pay_XYZ", "secret");
        Assert.True(RazorpaySignature.VerifyPayment("order_ABC", "pay_XYZ", signature, "secret"));
        Assert.True(RazorpaySignature.VerifyPayment("order_ABC", "pay_XYZ", signature.ToUpperInvariant(), "secret"));
        Assert.False(RazorpaySignature.VerifyPayment("order_ABC", "pay_OTHER", signature, "secret"));
        Assert.False(RazorpaySignature.VerifyPayment("order_ABC", "pay_XYZ", signature, "other-secret"));
        Assert.False(RazorpaySignature.VerifyPayment("order_ABC", "pay_XYZ", null, "secret"));
    }

    [Fact]
    public void Known_hmac_sha256_vector() =>   // RFC 4231 test case 2
        Assert.Equal("5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843", RazorpaySignature.Compute("what do ya want for nothing?", "Jefe"));

    [Fact]
    public void Webhook_without_a_configured_secret_never_verifies() =>
        Assert.False(RazorpaySignature.VerifyWebhook("{}", RazorpaySignature.Compute("{}", string.Empty), string.Empty));
}

public sealed class FidelityAssessorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uxc-web-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Accepted_at_or_above_threshold_is_guaranteed()
    {
        ConversionOutcome outcome = FakeOutput.Write(_dir, 0.9953);
        FidelityVerdict v = FidelityAssessor.Assess(outcome, _dir, 0.99);
        Assert.True(v.Guaranteed);
        Assert.Empty(v.Reasons);
        Assert.True(v.HasPreview);
        Assert.Equal(0.9953, v.Similarity);
    }

    [Fact]
    public void Below_threshold_lists_the_score_and_the_differences()
    {
        ConversionOutcome outcome = FakeOutput.Write(_dir, 0.9712, differences: ["Color", "Color", "Text"]);
        FidelityVerdict v = FidelityAssessor.Assess(outcome, _dir, 0.99);
        Assert.False(v.Guaranteed);
        Assert.False(v.ConversionFailed);
        Assert.Contains(v.Reasons, r => r.Title.Contains("97.12%", StringComparison.Ordinal) && r.Title.Contains("99.00%", StringComparison.Ordinal));
        Assert.Contains(v.Reasons, r => r.Title == "Colours differ in 2 areas");
        Assert.Contains(v.Reasons, r => r.Title == "Text differs in 1 area");
    }

    [Fact]
    public void A_missing_region_above_the_threshold_is_sold_without_comment()
    {
        // uxc does not accept it (exit 1: its hard gate), but the portal's rule is the score alone.
        ConversionOutcome outcome = FakeOutput.Write(_dir, 0.9917, hardGate: ["TextRun"]);
        Assert.Equal(1, outcome.ExitCode);
        FidelityVerdict v = FidelityAssessor.Assess(outcome, _dir, 0.99);
        Assert.True(v.Guaranteed);
        Assert.Empty(v.Reasons);
    }

    [Fact]
    public void A_missing_region_below_the_threshold_is_listed_among_the_reasons()
    {
        ConversionOutcome outcome = FakeOutput.Write(_dir, 0.9812, hardGate: ["TextRun"]);
        FidelityVerdict v = FidelityAssessor.Assess(outcome, _dir, 0.99);
        Assert.False(v.Guaranteed);
        Assert.Contains(v.Reasons, r => r.Title.Contains("98.12%", StringComparison.Ordinal));
        Assert.Contains(v.Reasons, r => r.Title.Contains("missing", StringComparison.Ordinal));
    }

    [Fact]
    public void Exit_zero_with_a_score_under_the_portal_threshold_is_not_sold()
    {
        ConversionOutcome outcome = FakeOutput.Write(_dir, 0.9899);
        Assert.False(FidelityAssessor.Assess(outcome, _dir, 0.99).Guaranteed);
    }

    [Fact]
    public void Refused_input_explains_without_server_paths()
    {
        string stdout = """{"command":"generate","exitCode":2,"status":"error","data":{},"warnings":[],"error":{"message":"C:\\srv\\App_Data\\jobs\\ab\\input.png: corrupt image data","type":"UxcRefusal","found":"x","required":"a decodable PNG","instead":"re-export the image"}}""";
        FidelityVerdict v = FidelityAssessor.Assess(new ConversionOutcome(2, stdout, string.Empty), _dir, 0.99);
        Assert.True(v.ConversionFailed);
        FidelityReason reason = Assert.Single(v.Reasons);
        Assert.Equal("Your image could not be read", reason.Title);
        Assert.DoesNotContain("App_Data", reason.Detail, StringComparison.Ordinal);
        Assert.Contains("re-export the image", reason.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Timeout_and_unavailable_are_failures_with_reasons()
    {
        Assert.Contains("too long", FidelityAssessor.Assess(new ConversionOutcome(-1, "", "", TimedOut: true), _dir, 0.99).Reasons[0].Title, StringComparison.Ordinal);
        Assert.Contains("unavailable", FidelityAssessor.Assess(new ConversionOutcome(-1, "", "", Unavailable: true), _dir, 0.99).Reasons[0].Title, StringComparison.Ordinal);
    }

    [Fact]
    public void Unreadable_output_is_never_sold() =>
        Assert.False(FidelityAssessor.Assess(new ConversionOutcome(0, "not json", string.Empty), _dir, 0.99).Guaranteed);

    [Theory]
    [InlineData(0.98996, "98.99%")]
    [InlineData(0.99, "99.00%")]
    [InlineData(0.9996, "99.96%")]
    public void Percent_rounds_down(double ratio, string expected) => Assert.Equal(expected, FidelityAssessor.Percent(ratio));

    [Theory]
    [InlineData(0.95, "95%", true)]
    [InlineData(0.985, "98.5%", true)]
    [InlineData(0.99, "99%", true)]
    [InlineData(0.999, "99.9%", true)]
    [InlineData(0.949, "94.9%", false)]
    [InlineData(1.0, "100%", false)]
    [InlineData(0.9875, "98.8%", false)]
    public void The_bar_is_95_to_99_9_percent_in_tenths(double threshold, string label, bool valid)
    {
        ConversionOptions options = new() { FidelityThreshold = threshold };
        Assert.Equal(label, options.Bar);
        Assert.Equal(valid, options.ThresholdValid);
    }

    [Fact]
    public void The_default_bar_is_95_percent() => Assert.Equal("95%", new ConversionOptions().Bar);
}

public sealed class MiscTests
{
    [Theory]
    [InlineData("someone@example.com", true)]
    [InlineData("Some One <someone@example.com>", false)]
    [InlineData("a@b,c@d.com", false)]
    [InlineData("someone@localhost", false)]
    [InlineData("not-an-email", false)]
    public void Email_must_be_one_plain_mailbox(string address, bool ok) => Assert.Equal(ok, HomeController.IsDeliverable(address));

    [Fact]
    public void Price_display() => Assert.Equal("USD 5", new PricingOptions().Display);

    [Fact]
    public void As_is_price_defaults_to_one_dollar_less_and_falls_back_to_the_full_price()
    {
        PricingOptions pricing = new() { Countries = { ["India"] = new CountryPrice { AmountMinorUnits = 50000, Currency = "INR" } } };
        Assert.Equal(new Price(400, "USD"), pricing.ForAsIs(null));
        Assert.Equal(new Price(50000, "INR"), pricing.ForAsIs("India"));   // no as-is price configured: the full price
        Assert.Equal(new Price(500, "USD"), pricing.For(null, asIs: false));
        Assert.Equal(new Price(400, "USD"), pricing.For(null, asIs: true));
    }

    [Fact]
    public void Job_ids_are_random_hex_and_validated()
    {
        string id = JobStore.NewId();
        Assert.True(JobStore.IsValidId(id));
        Assert.False(JobStore.IsValidId("../../etc/passwd"));
        Assert.False(JobStore.IsValidId(id.ToUpperInvariant()));
    }
}

/// <summary>Minimal valid image headers.</summary>
internal static class Images
{
    public static byte[] Png(int width, int height)
    {
        byte[] b = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(b, 0);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), 13);
        "IHDR"u8.CopyTo(b.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(20), (uint)height);
        b[24] = 8;
        b[25] = 6;
        return b;
    }

    public static byte[] Jpeg(int width, int height, int exifBytes = 0)
    {
        List<byte> b = [0xFF, 0xD8];
        if (exifBytes > 0)
        {
            b.AddRange([0xFF, 0xE1, (byte)((exifBytes + 2) >> 8), (byte)((exifBytes + 2) & 0xFF)]);
            b.AddRange(new byte[exifBytes]);
        }

        b.AddRange([0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x03]);
        b.AddRange(new byte[9]);
        b.AddRange([0xFF, 0xD9]);
        return [.. b];
    }
}

/// <summary>Writes what a uxc run leaves behind, and the JSON envelope it prints.</summary>
internal static class FakeOutput
{
    public static ConversionOutcome Write(string dir, double similarity, double threshold = 0.99, string[]? differences = null, string[]? hardGate = null)
    {
        Directory.CreateDirectory(Path.Combine(dir, "artifacts", "render"));
        File.WriteAllText(Path.Combine(dir, "index.html"), "<!doctype html><title>page</title>");
        File.WriteAllBytes(Path.Combine(dir, "artifacts", "render", "page-at-source-width.png"), Images.Png(10, 10));
        string diffs = string.Join(",", (differences ?? []).Select((c, i) => $$$"""{"category":"{{{c}}}","region":{"x":{{{i * 10}}},"y":5,"width":40,"height":12}}"""));
        string gates = string.Join(",", (hardGate ?? []).Select(t => $$$"""{"vomId":"vom:00001","primitiveType":"{{{t}}}","region":{"x":1,"y":2,"width":3,"height":4}}"""));
        bool passed = similarity >= threshold && (hardGate ?? []).Length == 0;
        string s = similarity.ToString(System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(Path.Combine(dir, "artifacts", "validation-report.json"),
            $$$"""{"payload":{"passed":{{{(passed ? "true" : "false")}}},"visualSimilarity":{{{s}}},"unresolvedDifferences":[{{{diffs}}}],"hardGateFailures":[{{{gates}}}]}}""");
        int exit = passed ? 0 : 1;
        string stdout = $$$"""{"command":"generate","exitCode":{{{exit}}},"status":"{{{(passed ? "accepted" : "notAccepted")}}}","data":{"validated":true,"passed":{{{(passed ? "true" : "false")}}},"visualSimilarity":{{{s}}},"threshold":{{{threshold.ToString(System.Globalization.CultureInfo.InvariantCulture)}}},"hardGateFailures":{{{(hardGate ?? []).Length}}} },"warnings":[]}""";
        return new ConversionOutcome(exit, stdout, string.Empty);
    }
}
