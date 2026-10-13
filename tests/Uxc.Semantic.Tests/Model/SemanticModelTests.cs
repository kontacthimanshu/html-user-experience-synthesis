using System.Reflection;
using System.Text.RegularExpressions;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;
using Uxc.Testing;
using Uxc.Text.Effects;

namespace Uxc.Semantic.Tests.Model;

// Framework-neutral Semantic UI Model types (tasks.md T045; data-model §8–10; FR-043, FR-074, FR-121, SC-008).
public sealed class SemanticModelTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static ElementId Lay(int n) => new(IdStage.Lay, n);

    private static ElementId Vom(int n) => new(IdStage.Vom, n);

    // FR-043 and FR-074, as written in the spec, mapped to enum names (spaces and slashes removed).
    public static TheoryData<string> Fr043() =>
    [
        "TextInput", "PasswordInput", "NumericInput", "SearchInput", "TextArea", "Button", "Link", "Checkbox", "RadioButton",
        "Select", "Toggle", "Slider", "ProgressBar", "ListBox", "Label", "Heading", "Paragraph", "Badge", "Image", "Icon",
        "Avatar", "Card", "Panel", "Form", "FormGroup", "Navbar", "Sidebar", "Toolbar", "Tabs", "Accordion", "Table", "List",
        "Pagination", "Breadcrumb", "Modal", "Dialog", "Alert", "TooltipLike", "Tag", "StatusLabel", "Ribbon", "EyebrowText",
        "DecorativeText", "Unknown",
    ];

    public static TheoryData<string> Fr074() =>
    [
        "Page", "Section", "Card", "Panel", "Form", "Fieldset", "Toolbar", "Navbar", "Sidebar", "Modal", "List", "Grid", "Table",
        "Row", "Column", "FlexGroup", "Unknown",
    ];

    [Theory]
    [MemberData(nameof(Fr043))]
    public void Every_FR043_type_is_a_control_or_container_type(string type)
    {
        Assert.True(Enum.TryParse<ControlType>(type, out _) || Enum.TryParse<ContainerType>(type, out _), type);
    }

    [Theory]
    [MemberData(nameof(Fr074))]
    public void Every_FR074_type_is_a_container_type(string type)
    {
        Assert.True(Enum.TryParse<ContainerType>(type, out _), type);
    }

    [Fact]
    public void Control_and_container_types_do_not_overlap_except_unknown()
    {
        Assert.Equal(["Unknown"], Enum.GetNames<ControlType>().Intersect(Enum.GetNames<ContainerType>()));
    }

    [Fact]
    public void Styled_text_types_are_always_non_interactive_and_other_types_default_by_kind()
    {
        foreach (ControlType t in SemanticTypeFacts.NonInteractiveText)
        {
            Assert.False(new SemanticControl { Id = Sem(1), VomId = Vom(1), Type = t, Confidence = Sure, Interactive = true }.Interactive);
        }

        Assert.True(new SemanticControl { Id = Sem(1), VomId = Vom(1), Type = ControlType.Button, Confidence = Sure }.Interactive);
        Assert.False(new SemanticControl { Id = Sem(1), VomId = Vom(1), Type = ControlType.Label, Confidence = Sure }.Interactive);
        Assert.False(new SemanticControl { Id = Sem(1), VomId = Vom(1), Type = ControlType.Button, Confidence = Sure, Interactive = false }.Interactive);
        Assert.Equal(5, SemanticTypeFacts.NonInteractiveText.Count);
    }

    [Theory]
    [InlineData(ControlStateFlags.On | ControlStateFlags.Off)]
    [InlineData(ControlStateFlags.Enabled | ControlStateFlags.Disabled)]
    [InlineData(ControlStateFlags.Open | ControlStateFlags.Collapsed)]
    [InlineData(ControlStateFlags.Error | ControlStateFlags.Success)]
    [InlineData(ControlStateFlags.Checked | ControlStateFlags.Indeterminate)]
    public void Opposite_state_flags_cannot_both_be_observed(ControlStateFlags flags)
    {
        Assert.Throws<ArgumentException>(() => new ControlState { Flags = flags });
    }

    [Fact]
    public void State_flags_combine_and_list_boxes_carry_their_selected_options()
    {
        ControlState s = new() { Flags = ControlStateFlags.Checked | ControlStateFlags.Focused | ControlStateFlags.Enabled, SelectedOptions = ["Development", "Test"] };

        Assert.True(s.Flags.HasFlag(ControlStateFlags.Focused));
        Assert.Equal(["Development", "Test"], s.SelectedOptions);
        Assert.Equal(ControlStateFlags.None, ControlState.None.Flags);
    }

    [Fact]
    public void A_text_effect_that_cannot_be_reproduced_raster_preserves_the_region()
    {
        TextEffectSet reproducible = new()
        {
            Uppercase = new() { Confidence = 0.9, CssReproducible = true },
            Shadows = [new() { Confidence = 0.8, CssReproducible = true, Dx = 1, Dy = 1, Blur = 2, Color = new Color(0, 0, 0) }],
        };
        TextEffectSet warped = reproducible with
        {
            GradientFill = new() { Confidence = 0.7, CssReproducible = false, Angle = 90, Stops = [new(0, new Color(255, 0, 0)), new(1, new Color(0, 0, 255))] },
            FallbackReason = "gradient differs beyond the fidelity threshold",
        };

        Assert.False(reproducible.RasterPreserved);
        Assert.Equal(2, reproducible.All().Count());
        Assert.True(warped.RasterPreserved);
        Assert.False(TextEffectSet.None.RasterPreserved);
        Assert.Throws<ArgumentOutOfRangeException>(() => new UppercaseEffect { Confidence = 1.2, CssReproducible = true });
    }

    [Fact]
    public void A_value_becomes_a_design_token_only_from_three_uses()
    {
        Assert.Equal(3, new DesignToken<double>("radius-md", 8.75, 3).UsageCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => new DesignToken<double>("radius-md", 8.75, 2));
        Assert.Throws<ArgumentException>(() => new DesignToken<Color>(" ", new Color(255, 101, 0), 5));
        Assert.Empty(DesignTokenSet.Empty.Colors);
    }

    private static SemanticUiModel Form()
    {
        SemanticControl label = new() { Id = Sem(2), VomId = Vom(2), Type = ControlType.Label, Text = "Name", TextRecognized = true, LabelFor = Sem(3), Confidence = Sure };
        SemanticControl input = new() { Id = Sem(3), VomId = Vom(3), Type = ControlType.TextInput, Confidence = Sure, Relations = new() { HelpText = Sem(4) } };
        SemanticControl help = new() { Id = Sem(4), VomId = Vom(4), Type = ControlType.Paragraph, Confidence = Sure };
        SemanticContainer row = new() { Id = Sem(5), Type = ContainerType.Row, LayoutNodeId = Lay(1), SourceGeometry = new Box(10, 60, 1085, 100), ChildIds = [Sem(2), Sem(3), Sem(4)], Confidence = Sure };
        SemanticContainer page = new() { Id = Sem(1), VomId = Vom(0), Type = ContainerType.Page, ChildIds = [Sem(5)], Confidence = Sure };
        return new SemanticUiModel
        {
            Id = "model",
            MockupId = "sha256:" + new string('0', 64),
            Page = page,
            Controls = [label, input, help],
            Containers = [page, row],
            Layout = [new LayoutNode { Id = Lay(1), ContainerId = Sem(5), Kind = LayoutKind.Vertical, OrderedChildren = [Sem(2), Sem(3), Sem(4)], Confidence = Sure }],
            Accessibility = new() { LabelLinks = [new(Sem(2), Sem(3))], AriaAttributes = [new(Sem(3), AccessibilityPropertyKind.DescribedBy, Sem(4).ToString())] },
        };
    }

    [Fact]
    public void A_consistent_model_has_no_problems()
    {
        Assert.Empty(Form().Problems());
    }

    [Fact]
    public void Dangling_references_wrong_stages_duplicates_and_a_wrong_page_are_problems()
    {
        SemanticUiModel m = Form();
        SemanticControl input = m.Controls[1];

        Assert.Contains(Problems(m with { Controls = [m.Controls[0] with { LabelFor = Sem(99) }, .. m.Controls.Skip(1)] }), p => p.Contains("labelFor", StringComparison.Ordinal));
        Assert.Contains(Problems(m with { Controls = [.. m.Controls, input] }), p => p.Contains("duplicate", StringComparison.Ordinal));
        Assert.Contains(Problems(m with { Controls = [.. m.Controls, input with { Id = Vom(7) }] }), p => p.Contains("sem:", StringComparison.Ordinal));
        Assert.Contains(Problems(m with { Controls = [m.Controls[0], input with { Relations = new() { AttachedButton = Sem(77) } }, m.Controls[2]] }), p => p.Contains("relations", StringComparison.Ordinal));
        Assert.Contains(Problems(m with { Page = m.Page with { Type = ContainerType.Section } }), p => p.Contains("Page", StringComparison.Ordinal));
        Assert.Contains(Problems(m with { Layout = [m.Layout[0] with { ContainerId = Sem(42) }] }), p => p.Contains("containerId", StringComparison.Ordinal));

        static IReadOnlyList<string> Problems(SemanticUiModel model) => model.Problems();
    }

    [Theory]
    [InlineData(ContainerType.Row)]
    [InlineData(ContainerType.Column)]
    [InlineData(ContainerType.FlexGroup)]
    public void Rows_columns_and_flex_groups_exist_only_as_layout_projections(ContainerType type)
    {
        SemanticUiModel m = Form();
        SemanticContainer bare = new() { Id = Sem(6), Type = type, Confidence = Sure };

        Assert.Contains((m with { Containers = [.. m.Containers, bare] }).Problems(), p => p.Contains("layout projection", StringComparison.Ordinal));
    }

    [Fact]
    public void The_model_types_name_no_html_css_or_bootstrap_concepts()
    {
        // SC-008, FR-121: type, member and enum names, and every string literal in the model sources.
        Regex forbidden = new(@"\b(btn|form-control|col-|div|span|input|textarea|select\b(?!ed)|className|cssClass|bootstrap)\b", RegexOptions.IgnoreCase);
        Type[] types = [.. typeof(SemanticUiModel).Assembly.GetTypes().Where(t => t.Namespace == "Uxc.Semantic.Model")];
        Assert.NotEmpty(types);
        foreach (Type t in types)
        {
            Assert.DoesNotMatch(@"(?i)bootstrap|html|css(?!reproducible)", t.Name);
            foreach (MemberInfo m in t.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.DoesNotMatch(@"(?i)bootstrap|html|classname", m.Name);
            }
        }

        string dir = Path.Combine(TestPaths.RepositoryRoot, "src", "Uxc.Semantic", "Model");
        foreach (string file in Directory.EnumerateFiles(dir, "*.cs"))
        {
            foreach (Match literal in Regex.Matches(File.ReadAllText(file), "\"(?:[^\"\\\\]|\\\\.)*\""))
            {
                Assert.DoesNotMatch(forbidden, literal.Value);
                Assert.DoesNotMatch("<[a-z]", literal.Value);
            }
        }
    }

    [Fact]
    public void The_page_is_found_among_the_containers_by_id()
    {
        SemanticUiModel m = Form();

        Assert.Empty((m with { Page = m.Page with { ChildIds = [.. m.Page.ChildIds] } }).Problems());
        Assert.Contains((m with { Containers = [.. m.Containers.Skip(1)] }).Problems(), p => p.Contains("listed among the containers", StringComparison.Ordinal));
    }
}
