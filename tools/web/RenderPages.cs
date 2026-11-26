#:project ../../src/Uxc.Rendering/Uxc.Rendering.csproj

// Screenshots local HTML pages with uxc's pinned Chrome, driven over the DevTools Protocol (the same browser and
// flags as uxc's own renders). Used by build_images.py:
//
//     dotnet run tools/web/RenderPages.cs -- <page.html> <width> <height> <out.png> [<page.html> <width> <height> <out.png> ...]

using System.Globalization;
using Uxc.Rendering.Cdp;

if (args.Length == 0 || args.Length % 4 != 0)
{
    Console.Error.WriteLine("usage: RenderPages.cs <page.html> <width> <height> <out.png> [...]");
    return 2;
}

await using CdpBrowser browser = await CdpBrowser.LaunchAsync();
for (int i = 0; i < args.Length; i += 4)
{
    int width = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
    int height = int.Parse(args[i + 2], CultureInfo.InvariantCulture);
    await browser.SetViewportAsync(width, height);
    await browser.NavigateAsync(args[i]);
    await File.WriteAllBytesAsync(args[i + 3], await browser.CaptureScreenshotAsync());
    Console.WriteLine($"{args[i + 3]} ({width} x {height})");
}

return 0;
