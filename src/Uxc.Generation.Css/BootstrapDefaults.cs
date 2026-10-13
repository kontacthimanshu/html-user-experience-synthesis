using System.Collections.Frozen;

namespace Uxc.Generation.Css;

/// <summary>The visual property groups a Bootstrap rule can set and <c>uxc.css</c> must then set itself (FR-146/147).</summary>
[Flags]
public enum VisualProperty
{
    /// <summary>None of the groups.</summary>
    None = 0,

    /// <summary><c>color</c>.</summary>
    Colour = 1,

    /// <summary><c>background</c>, <c>background-color</c>, <c>background-image</c>.</summary>
    Background = 2,

    /// <summary><c>border</c> and its longhands, radius excepted.</summary>
    Border = 4,

    /// <summary><c>border-radius</c> and its longhands.</summary>
    Radius = 8,

    /// <summary><c>padding</c> and its longhands.</summary>
    Padding = 16,

    /// <summary><c>font</c>, <c>font-size</c>, <c>font-weight</c>, <c>font-family</c>, <c>line-height</c>.</summary>
    Font = 32,

    /// <summary><c>box-shadow</c>.</summary>
    Shadow = 64,

    /// <summary>All seven groups.</summary>
    All = Colour | Background | Border | Radius | Padding | Font | Shadow,
}

/// <summary>What the vendored Bootstrap stylesheet does to an element carrying one class.</summary>
/// <param name="Class">The Bootstrap class.</param>
/// <param name="Sets">The groups its rules set on the element (static states: <c>.active</c>, <c>:checked</c>, <c>:not(…)</c>,
/// <c>[size]</c>, structural pseudo-classes; not hover, focus, active or disabled).</param>
/// <param name="Specificity">The highest specificity, in class-level selectors (a type selector beside them counting one more,
/// so that a rule written later with as many classes wins), of those rules that can match the generated markup.</param>
/// <param name="Draws">Bootstrap draws the element as a widget (a check box's box and mark, a bar's fill): a group the source
/// does not measure keeps Bootstrap's drawing rather than being neutralised away.</param>
public sealed record BootstrapClassDefaults(string Class, VisualProperty Sets, int Specificity, bool Draws = false);

/// <summary>
/// The properties each Bootstrap class the mapper emits sets (tasks.md T138; FR-146/147), from the vendored
/// <c>bootstrap.min.css</c> (5.3.8), counting only selectors whose classes the generated markup can carry.
/// </summary>
/// <remarks>
/// <see cref="CssGenerator"/> writes every group explicitly for an element carrying a class with <see cref="BootstrapClassDefaults.Sets"/>
/// (its measured value, else a neutral one), with a selector at least as specific as <see cref="BootstrapClassDefaults.Specificity"/>,
/// so no Bootstrap default shows through. A test re-derives the table from the vendored stylesheet.
/// </remarks>
public static class BootstrapDefaultsTable
{
    private const VisualProperty Box = VisualProperty.Colour | VisualProperty.Background | VisualProperty.Border | VisualProperty.Radius;

    /// <summary>Each class the mapper emits.</summary>
    public static FrozenDictionary<string, BootstrapClassDefaults> Classes { get; } = new BootstrapClassDefaults[]
    {
        new("btn", Box | VisualProperty.Padding | VisualProperty.Font, 1),
        new("form-control", Box | VisualProperty.Padding | VisualProperty.Font, 1),
        new("form-select", Box | VisualProperty.Padding | VisualProperty.Font, 3),   // .form-select[size]:not([size="1"])
        new("form-range", VisualProperty.Background | VisualProperty.Padding, 1),
        new("form-check", VisualProperty.Padding, 1),
        new("form-switch", VisualProperty.Padding, 1),
        new("form-check-input", VisualProperty.Background | VisualProperty.Border | VisualProperty.Radius, 3, Draws: true),   // .form-switch .form-check-input, :checked
        new("form-label", VisualProperty.None, 1),
        new("progress", VisualProperty.Background | VisualProperty.Radius | VisualProperty.Font, 1, Draws: true),
        new("progress-bar", VisualProperty.Colour | VisualProperty.Background, 1, Draws: true),
        new("badge", VisualProperty.Colour | VisualProperty.Radius | VisualProperty.Padding | VisualProperty.Font, 1),
        new("alert", Box | VisualProperty.Padding, 1),
        new("card", Box, 1),
        new("card-body", VisualProperty.Colour | VisualProperty.Padding, 1),
        new("table", VisualProperty.Border, 1),
        new("nav", VisualProperty.Padding, 1),
        new("nav-tabs", VisualProperty.Border | VisualProperty.Radius, 1),
        new("nav-item", VisualProperty.None, 1),
        new("nav-link", Box | VisualProperty.Padding | VisualProperty.Font, 4),   // .nav-tabs .nav-item.show .nav-link
        new("active", VisualProperty.Colour | VisualProperty.Background | VisualProperty.Border, 3),   // .nav-tabs .nav-link.active
        new("accordion", VisualProperty.Radius, 1),
        new("accordion-item", Box, 2),   // .accordion-item:first-of-type
        new("accordion-header", VisualProperty.None, 1),
        new("accordion-button", VisualProperty.All, 5),   // .accordion-item:last-of-type>.accordion-header .accordion-button.collapsed
        new("collapsed", VisualProperty.Colour | VisualProperty.Background | VisualProperty.Radius | VisualProperty.Shadow, 5),
        new("accordion-collapse", VisualProperty.Radius, 3),   // .accordion-item:last-of-type>.accordion-collapse
        new("collapse", VisualProperty.None, 1),
        new("show", VisualProperty.None, 1),
        new("accordion-body", VisualProperty.Padding, 1),
        new("breadcrumb", VisualProperty.Background | VisualProperty.Radius | VisualProperty.Padding | VisualProperty.Font, 1),
        new("breadcrumb-item", VisualProperty.Colour | VisualProperty.Padding, 2),   // .breadcrumb-item+.breadcrumb-item
        new("pagination", VisualProperty.Radius | VisualProperty.Padding, 1),
        new("page-item", VisualProperty.None, 1),
        new("page-link", Box | VisualProperty.Padding | VisualProperty.Font, 3),   // .page-item:first-child .page-link
        new("navbar", VisualProperty.Radius | VisualProperty.Padding, 1),
        new("list-unstyled", VisualProperty.Padding, 1),
        new("row", VisualProperty.None, 1),
        new("d-flex", VisualProperty.None, 1),
        new("flex-wrap", VisualProperty.None, 1),
    }.ToFrozenDictionary(c => c.Class, StringComparer.Ordinal);

    /// <summary>
    /// The cells of a <c>.table</c> (<c>.table&gt;:not(caption)&gt;*&gt;*</c>, one class and one type selector): padding, colour,
    /// background, bottom border and an inset shadow.
    /// </summary>
    public static BootstrapClassDefaults TableCells { get; } = new("table", VisualProperty.Colour | VisualProperty.Background | VisualProperty.Border | VisualProperty.Padding | VisualProperty.Shadow, 2);

    /// <summary>Whether an element carrying <paramref name="classes"/> is styled by a Bootstrap component rule.</summary>
    public static bool IsComponent(IEnumerable<string> classes) => Sets(classes) != VisualProperty.None;

    /// <summary>The groups Bootstrap sets on an element carrying <paramref name="classes"/>.</summary>
    public static VisualProperty Sets(IEnumerable<string> classes)
    {
        ArgumentNullException.ThrowIfNull(classes);
        return classes.Aggregate(VisualProperty.None, (all, c) => all | (Classes.TryGetValue(c, out BootstrapClassDefaults? d) ? d.Sets : VisualProperty.None));
    }

    /// <summary>The specificity, in classes, a <c>uxc.css</c> rule written later needs to win on an element carrying <paramref name="classes"/>.</summary>
    public static int Specificity(IEnumerable<string> classes)
    {
        ArgumentNullException.ThrowIfNull(classes);
        return classes.Select(c => Classes.TryGetValue(c, out BootstrapClassDefaults? d) && d.Sets != VisualProperty.None ? d.Specificity : 1).DefaultIfEmpty(1).Max();
    }

    /// <summary>Whether Bootstrap draws an element carrying <paramref name="classes"/> as a widget.</summary>
    public static bool Draws(IEnumerable<string> classes)
    {
        ArgumentNullException.ThrowIfNull(classes);
        return classes.Any(c => Classes.TryGetValue(c, out BootstrapClassDefaults? d) && d.Draws);
    }
}
