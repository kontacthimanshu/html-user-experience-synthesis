using Uxc.Core.Configuration;
using Uxc.Core.Errors;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;

namespace Uxc.Core.Tests.Errors;

// Errors portion of tasks.md T024 (written first, for T022).
public sealed class ExitCodeTests
{
    [Fact]
    public void Numeric_values_match_the_cli_contract()
    {
        // contracts/cli.md §8
        Assert.Equal(0, (int)ExitCode.Success);
        Assert.Equal(1, (int)ExitCode.NotAccepted);
        Assert.Equal(2, (int)ExitCode.InputRefused);
        Assert.Equal(3, (int)ExitCode.LedgerViolation);
        Assert.Equal(4, (int)ExitCode.InvalidRequest);
        Assert.Equal(5, (int)ExitCode.EnvironmentUnavailable);
        Assert.Equal(6, (int)ExitCode.InternalError);
        Assert.Equal(7, Enum.GetValues<ExitCode>().Length);
    }

    [Fact]
    public void Severity_follows_the_contract_order_not_the_numbers()
    {
        // "the most severe wins, 6 > 3 > 5 > 2 > 4 > 1 > 0"
        ExitCode[] expected =
        [
            ExitCode.InternalError, ExitCode.LedgerViolation, ExitCode.EnvironmentUnavailable,
            ExitCode.InputRefused, ExitCode.InvalidRequest, ExitCode.NotAccepted, ExitCode.Success,
        ];

        Assert.Equal(expected, Enum.GetValues<ExitCode>().OrderByDescending(ExitCodes.Severity));
    }

    [Theory]
    [InlineData(new[] { 0, 1 }, 1)]
    [InlineData(new[] { 4, 2 }, 2)]      // input refused outranks invalid request
    [InlineData(new[] { 2, 5 }, 5)]
    [InlineData(new[] { 5, 3 }, 3)]      // a ledger violation outranks a missing environment
    [InlineData(new[] { 3, 6 }, 6)]
    [InlineData(new[] { 1, 4, 0, 2 }, 2)]
    public void Most_severe_wins(int[] codes, int expected)
    {
        Assert.Equal((ExitCode)expected, ExitCodes.MostSevere(codes.Select(c => (ExitCode)c)));
    }

    [Fact]
    public void Most_severe_of_nothing_is_success()
    {
        Assert.Equal(ExitCode.Success, ExitCodes.MostSevere([]));
    }

    [Fact]
    public void Refusals_carry_found_required_instead_and_an_exit_code()
    {
        UxcRefusal r = new(ExitCode.InputRefused, found: "'logo.svg' is an SVG image",
            required: "PNG, JPG, JPEG, WEBP, BMP, GIF, TIFF or PXR", instead: "export the mock-up as PNG");

        Assert.Equal(ExitCode.InputRefused, r.ExitCode);
        Assert.Equal("'logo.svg' is an SVG image", r.Found);
        Assert.Equal("PNG, JPG, JPEG, WEBP, BMP, GIF, TIFF or PXR", r.Required);
        Assert.Equal("export the mock-up as PNG", r.Instead);
        Assert.Equal("Found: 'logo.svg' is an SVG image. Required: PNG, JPG, JPEG, WEBP, BMP, GIF, TIFF or PXR. Instead: export the mock-up as PNG.", r.Message);
    }

    [Theory]
    [InlineData(ExitCode.Success)]
    [InlineData(ExitCode.NotAccepted)]
    [InlineData(ExitCode.LedgerViolation)]
    [InlineData(ExitCode.InternalError)]
    public void Refusals_only_use_refusal_exit_codes(ExitCode code)
    {
        // A refusal is a rejected input, request or environment (2, 4, 5); the other codes are not refusals.
        Assert.Throws<ArgumentOutOfRangeException>(() => new UxcRefusal(code, "f", "r", "i"));
    }

    [Theory]
    [InlineData("", "r", "i")]
    [InlineData("f", " ", "i")]
    [InlineData("f", "r", "")]
    public void Refusal_text_must_not_be_blank(string found, string required, string instead)
    {
        Assert.Throws<ArgumentException>(() => new UxcRefusal(ExitCode.InvalidRequest, found, required, instead));
    }

    [Fact]
    public void Exceptions_map_to_their_exit_codes()
    {
        Assert.Equal(ExitCode.InvalidRequest, ExitCodes.For(new UxcRefusal(ExitCode.InvalidRequest, "f", "r", "i")));
        Assert.Equal(ExitCode.InvalidRequest, ExitCodes.For(new ConfigurationRefusedException("c.json", "f", "r", "i")));
        Assert.Equal(ExitCode.LedgerViolation, ExitCodes.For(new LedgerViolationException("primitives", [new ElementId(IdStage.Px, 1)], "m")));
        Assert.Equal(ExitCode.InternalError, ExitCodes.For(new InvalidOperationException("bug")));
    }

    [Fact]
    public void Configuration_refusals_are_uxc_refusals()
    {
        UxcRefusal r = new ConfigurationRefusedException("c.json", "x = 1", "x >= 2", "fix x");

        Assert.Equal(ExitCode.InvalidRequest, r.ExitCode);
        Assert.Contains("c.json", r.Message, StringComparison.Ordinal);
    }
}
