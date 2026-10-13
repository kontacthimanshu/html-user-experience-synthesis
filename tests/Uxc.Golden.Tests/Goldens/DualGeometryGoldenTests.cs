using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Cli.Commands;
using Uxc.Core.Geometry;
using Uxc.Core.Run;
using Uxc.Golden.Tests.Harness;
using Uxc.Rendering;
using Uxc.Spatial;
using Uxc.Testing;
using static Uxc.Golden.Tests.Goldens.GoldenPixels;

namespace Uxc.Golden.Tests.Goldens;

// The US6 synthetic golden (tasks.md T124): two-aligned-inputs. Its files agree, every text and value box is exact ink, the
// two fields are drawn exactly aligned (left edge, width, height; 80 px apart), and its `relations` name spatial-graph
// relations between items it defines. expected.json is review.status "draft": provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class DualGeometryGoldenTests
{
    private const string Name = "two-aligned-inputs";

    private static readonly string Dir = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", Name);

    private static readonly Lazy<PixelMatrix> Mockup = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup.png")));

    private static GoldenExpectation Expectation => GoldenExpectation.Load(Dir);

    private static ExpectedControl Control(string id) => Expectation.Controls.Single(c => c.Id == id);

    public static TheoryData<string, string> InkBoxes => new()
    {
        { "title", "box" }, { "label-email", "box" }, { "label-password", "box" }, { "email", "valueBox" }, { "password", "valueBox" },
    };

    [Fact]
    public void The_golden_is_complete_and_its_viewport_size_and_digest_agree()
    {
        foreach (string file in new[] { "fixture.html", "mockup.png", "expected.json" })
        {
            Assert.True(File.Exists(Path.Combine(Dir, file)), file);
        }

        using JsonDocument raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "expected.json")));
        Assert.True(Expectation.IsProvisional);
        Assert.Equal(new Viewport(1280, 800), GoldenRenderCommand.ReadViewport("fixture.html", File.ReadAllText(Path.Combine(Dir, "fixture.html"))));
        Assert.Equal((1280, 800), (Mockup.Value.Width, Mockup.Value.Height));
        Assert.Equal(raw.RootElement.GetProperty("source").GetProperty("mockupSha256").GetString(), Digest.OfFile(Path.Combine(Dir, "mockup.png")));
    }

    [Theory]
    [MemberData(nameof(InkBoxes))]
    public void Text_and_value_boxes_are_the_exact_ink_bounds(string id, string field)
    {
        ExpectedControl c = Control(id);
        Box box = field == "box" ? c.Box : JsonSerializer.Deserialize<Box>(c.Extra[field].GetRawText());
        AssertTightInk(Mockup.Value, box, Mockup.Value[box.X - 1, box.Y - 1], $"{id}.{field}");
    }

    [Fact]
    public void The_two_fields_are_drawn_exactly_aligned_and_the_labels_link_them()
    {
        Box email = Control("email").Box, password = Control("password").Box;

        Assert.Equal((email.X, email.Width, email.Height), (password.X, password.Width, password.Height));
        Assert.Equal(80, password.Y - email.Y);
        AssertEdges(Mockup.Value, email, Hex("ced4da"), Hex("ffffff"), "email");
        AssertEdges(Mockup.Value, password, Hex("ced4da"), Hex("ffffff"), "password");
        Assert.Equal(("TextInput", "PasswordInput"), (Control("email").Type, Control("password").Type));
        Assert.Equal("email", Control("label-email").Extra["labelFor"].GetString());
        Assert.Equal("password", Control("label-password").Extra["labelFor"].GetString());
    }

    [Fact]
    public void Every_relation_names_known_items_and_a_spatial_graph_kind_and_holds_in_the_boxes()
    {
        JsonElement[] relations = [.. Expectation.Extra["relations"].EnumerateArray()];
        Assert.NotEmpty(relations);
        foreach (JsonElement r in relations)
        {
            Box from = Control(r.GetProperty("from").GetString()!).Box, to = Control(r.GetProperty("to").GetString()!).Box;
            RelationKind kind = Enum.Parse<RelationKind>(r.GetProperty("kind").GetString()!);
            Assert.Equal("US6", r.GetProperty("assertFrom").GetString());
            Assert.True(kind switch
            {
                RelationKind.AlignedLeftWith => from.X == to.X,
                RelationKind.SameWidthAs => from.Width == to.Width,
                RelationKind.SameHeightAs => from.Height == to.Height,
                RelationKind.Above => from.Bottom <= to.Y,
                RelationKind.Below => from.Y >= to.Bottom,
                _ => false,
            }, $"{r} does not hold for {from} and {to}");
        }
    }

    [Fact]
    public async Task A_fresh_render_on_the_recording_platform_reproduces_the_committed_mockup()
    {
        using JsonDocument raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "expected.json")));
        if (RenderSnapshot.CurrentPlatform != raw.RootElement.GetProperty("source").GetProperty("renderedOn").GetString())
        {
            return;   // mockup.png is committed once and never regenerated per platform
        }

        await using PageRenderer renderer = await PageRenderer.LaunchAsync();
        PageRender render = await renderer.RenderAsync(Path.Combine(Dir, "fixture.html"), new Viewport(1280, 800));
        Assert.Equal(File.ReadAllBytes(Path.Combine(Dir, "mockup.png")), render.Png);
    }
}
