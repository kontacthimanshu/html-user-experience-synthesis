using Uxc.Text.Tests.Ocr;

namespace Uxc.Text.Tests;

/// <summary>
/// The OCR version guard (tasks.md T013, T067): the native engine on this machine is the one pinned for every platform,
/// so recognised text, and with it the generated HTML, is identical everywhere. CI runs this class on its own after the
/// main test run; a mismatch names both versions and is never loosened.
/// </summary>
public sealed class OcrEngineVersionTests
{
    [OcrFact]
    public void The_native_engine_is_the_pinned_engine_version()
    {
        string pinned = OcrFixture.Pin("engineVersion").GetString() ?? string.Empty;

        Assert.False(string.IsNullOrWhiteSpace(pinned), "engineVersion is empty in tools/tessdata-version.json");
        Assert.True(OcrFixture.Recognizer.EngineVersion == pinned,
            $"TessVersion() is {OcrFixture.Recognizer.EngineVersion} on {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}; tools/tessdata-version.json pins {pinned}");
    }

    [Fact]
    public void Linux_packages_are_pinned_to_exact_versions()
    {
        string[] packages = [.. OcrFixture.Pin("linuxPackages").EnumerateArray().Select(p => p.GetString() ?? string.Empty)];

        Assert.NotEmpty(packages);
        Assert.All(packages, p => Assert.Matches(@"^[a-z0-9.+-]+=[0-9][A-Za-z0-9.+~:-]*$", p));
        Assert.Contains(packages, p => p.StartsWith("libtesseract5=" + OcrFixture.Pin("engineVersion").GetString() + "-", StringComparison.Ordinal));
    }
}
