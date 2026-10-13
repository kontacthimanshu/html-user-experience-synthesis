using Uxc.Core.Configuration;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Overrides;

/// <summary>The model with the overrides applied, and what the run report says about them.</summary>
/// <param name="Model">The corrected model; <see cref="SemanticUiModel.OverridesApplied"/> lists every override applied.</param>
/// <param name="Notes">One line per override not applied: unresolved, or not applicable to the element it found.</param>
public sealed record OverrideOutcome(SemanticUiModel Model, IReadOnlyList<string> Notes);

/// <summary>
/// Applies resolved overrides to the Semantic UI Model (tasks.md T197; FR-194–FR-199; contracts/overrides.md): corrections at the
/// semantic-model layer, so generated HTML is never edited by hand. Geometry is never changed (US14 scenario 3).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>controlType / containerType</b>: the element's control (container) takes the type; its confidence becomes Confirmed with
/// source Override (data-model §7: ManualOverride → Confirmed).</item>
/// <item><b>layout</b>: the container's layout node takes the kind, and a grid's columns and rows, and the gap; its realisation is
/// dropped, so generation derives one for the new kind.</item>
/// <item><b>text</b>: the control's text (and its single text line's) is replaced and marked recognised.</item>
/// <item><b>responsive</b>: the container's layout node takes the breakpoint (in px, from <c>responsive.breakpoints</c>) and its
/// children's spans, in order, from that width up.</item>
/// <item><b>confidenceDecision</b>: <c>acceptProbable</c> gives a control its Probable winning type (from the candidate scoring);
/// <c>keepGeneric</c> makes it a generic Unknown region. Both Confirmed, source Override.</item>
/// </list>
/// An override whose element holds no control (or container) of the kind it corrects is not applied and is reported. Every
/// override applied is recorded (<see cref="AppliedOverride"/>, keyed by the semantic id, as the explanations list it); unresolved
/// overrides are reported, never applied. Conflicts are refused before this (<see cref="OverrideResolution.ThrowIfConflicts"/>).
/// </remarks>
public static class OverrideApplier
{
    /// <summary>Applies <paramref name="resolution"/> to <paramref name="model"/>.</summary>
    /// <param name="model">The model.</param>
    /// <param name="resolution">The resolved overrides (conflict-free).</param>
    /// <param name="probableWinner">The winning candidate type of a VOM element, when at least Probable; for <c>acceptProbable</c>.</param>
    /// <param name="responsive">The responsive settings: breakpoint names to px.</param>
    public static OverrideOutcome Apply(SemanticUiModel model, OverrideResolution resolution, Func<ElementId, string?> probableWinner, ResponsiveConfig responsive)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(resolution);
        ArgumentNullException.ThrowIfNull(probableWinner);
        ArgumentNullException.ThrowIfNull(responsive);
        if (resolution.Conflicts.Count > 0)
        {
            throw new OverrideConflictException(resolution.Conflicts);
        }

        List<SemanticControl> controls = [.. model.Controls];
        List<SemanticContainer> containers = [.. model.Containers];
        List<LayoutNode> layout = [.. model.Layout];
        List<TextContent> texts = [.. model.TextContent];
        List<AppliedOverride> applied = [.. model.OverridesApplied];
        List<UnknownRegion> unknown = [.. model.UnknownRegions];
        List<StyleRef> styleRefs = [.. model.StyleRefs];
        List<string> notes = [.. resolution.UnresolvedNotes()];
        Confidence confirmed = new(1, ConfidenceState.Confirmed, ConfidenceSource.Override);

        foreach (ResolvedOverride r in resolution.Resolved.OrderBy(r => r.Override.Index))
        {
            ManualOverride o = r.Override;
            ElementId vom = r.ElementId;
            int control = controls.FindIndex(c => c.VomId == vom);
            if (control < 0 && o.Kind is OverrideKind.Text or OverrideKind.ControlType or OverrideKind.ConfidenceDecision)
            {
                // A text line is corrected through the control that owns it.
                ElementId? owner = texts.FirstOrDefault(t => t.VomId == vom)?.SemanticId;
                control = owner is ElementId id ? controls.FindIndex(c => c.Id == id) : -1;
            }

            int container = containers.FindIndex(c => c.VomId == vom);

            // A generic region (an Unknown container, say a probable field below the confirmed threshold) becomes a control when a
            // control type is given or its Probable reading accepted: the spec's own case, UnknownControl → TextInput (US14).
            if (control < 0 && container >= 0 && containers[container].Type == ContainerType.Unknown
                && (o.Value is ControlTypeOverride || o.Value is ConfidenceDecisionOverride { Decision: ConfidenceDecision.AcceptProbable }))
            {
                control = Promote(container, controls, containers, layout, texts, unknown, styleRefs);
                container = -1;
            }

            int node = container >= 0 ? layout.FindIndex(n => n.ContainerId == containers[container].Id) : -1;
            ElementId? target = null;
            string? why = null;
            switch (o.Value)
            {
                case ControlTypeOverride t when control >= 0:
                    controls[control] = controls[control] with { Type = t.Type, Confidence = confirmed };
                    target = controls[control].Id;
                    break;

                case ContainerTypeOverride t when container >= 0:
                    containers[container] = containers[container] with { Type = t.Type, Confidence = confirmed };
                    target = containers[container].Id;
                    break;

                case LayoutOverride l when node >= 0:
                    layout[node] = layout[node] with
                    {
                        Kind = l.Layout,
                        Grid = l.Layout == LayoutKind.Grid ? Grid(l, layout[node]) : null,
                        Gaps = l.Gap is double gap ? new LayoutGaps(gap, gap) : layout[node].Gaps,
                        Realisation = null,
                        Confidence = confirmed,
                    };
                    target = containers[container].Id;
                    break;

                case TextOverride t when control >= 0:
                {
                    SemanticControl c = controls[control];
                    controls[control] = c with { Text = t.Text, TextRecognized = true };
                    int[] lines = [.. texts.Select((x, i) => (x, i)).Where(p => p.x.SemanticId == c.Id).Select(p => p.i)];
                    if (lines.Length == 1)
                    {
                        texts[lines[0]] = texts[lines[0]] with { Text = t.Text };
                    }

                    target = c.Id;
                    break;
                }

                case ResponsiveOverride s when node >= 0:
                {
                    // Spans are the children's, in order, from the stacking width up.
                    int? stack = s.StackBelow is string bp ? Width(bp, responsive.Breakpoints) : layout[node].ResponsiveHints.StackBelow;
                    int from = stack ?? Width(responsive.StackBelow, responsive.Breakpoints);
                    layout[node] = layout[node] with
                    {
                        ResponsiveHints = layout[node].ResponsiveHints with
                        {
                            StackBelow = stack,
                            Spans = s.Spans is { } spans ? [.. spans.Select(span => new ResponsiveSpan(from, span))] : layout[node].ResponsiveHints.Spans,
                        },
                    };
                    target = containers[container].Id;
                    break;
                }

                case ConfidenceDecisionOverride { Decision: ConfidenceDecision.KeepGeneric } when control >= 0:
                    controls[control] = controls[control] with { Type = ControlType.Unknown, Confidence = confirmed };
                    target = controls[control].Id;
                    break;

                case ConfidenceDecisionOverride { Decision: ConfidenceDecision.AcceptProbable } when control >= 0:
                    if (probableWinner(controls[control].VomId) is string winner && Enum.TryParse(winner, out ControlType type) && Enum.IsDefined(type))
                    {
                        controls[control] = controls[control] with { Type = type, Confidence = confirmed };
                        target = controls[control].Id;
                    }
                    else
                    {
                        why = "it has no Probable control candidate to accept";
                    }

                    break;

                default:
                    why = $"{vom} holds no {(o.Kind is OverrideKind.ContainerType or OverrideKind.Layout or OverrideKind.Responsive ? "container" : "control")} it applies to";
                    break;
            }

            if (target is ElementId sem)
            {
                applied.Add(new AppliedOverride(sem, o.Kind, o.Value.Describe(), o.Author, o.Note));
            }
            else
            {
                notes.Add($"override overrides[{o.Index}] ({OverridesLoader.KindName(o.Kind)} on {o.TargetId}) not applied: {why}");
            }
        }

        SemanticUiModel corrected = model with
        {
            Controls = [.. controls.OrderBy(c => c.Id)],
            Containers = containers,
            Layout = layout,
            TextContent = texts,
            OverridesApplied = applied,
            UnknownRegions = unknown,
            StyleRefs = styleRefs,
        };
        return new OverrideOutcome(corrected, notes);
    }

    // The generic region at containers[index] as a control: the same id, its own box, its text lines; its child text controls
    // (lines with no specialised reading) folded into it, its layout node and its generic-region record dropped. Returns the new
    // control's index.
    private static int Promote(int index, List<SemanticControl> controls, List<SemanticContainer> containers, List<LayoutNode> layout,
        List<TextContent> texts, List<UnknownRegion> unknown, List<StyleRef> styleRefs)
    {
        SemanticContainer region = containers[index];
        HashSet<ElementId> folded = [.. region.ChildIds.Where(id => controls.Any(c => c.Id == id && c.Type == ControlType.Unknown
            && texts.Any(t => t.SemanticId == id)))];
        string? text = string.Join(' ', controls.Where(c => folded.Contains(c.Id) && !string.IsNullOrEmpty(c.Text)).Select(c => c.Text)) is { Length: > 0 } t ? t : null;
        HashSet<ElementId> foldedVoms = [.. controls.Where(c => folded.Contains(c.Id)).Select(c => c.VomId)];
        controls.RemoveAll(c => folded.Contains(c.Id));
        for (int i = 0; i < texts.Count; i++)
        {
            if (folded.Contains(texts[i].SemanticId))
            {
                texts[i] = texts[i] with { SemanticId = region.Id };
            }
        }

        styleRefs.RemoveAll(r => folded.Contains(r.SemanticId));
        unknown.RemoveAll(u => u.VomId == region.VomId || foldedVoms.Contains(u.VomId));
        layout.RemoveAll(n => n.ContainerId == region.Id);
        containers.RemoveAt(index);
        controls.Add(new SemanticControl
        {
            Id = region.Id,
            VomId = region.VomId!.Value,
            SourceGeometry = region.SourceGeometry,
            Type = ControlType.Unknown,
            Text = text,
            TextRecognized = text is not null,
            Confidence = region.Confidence,
        });
        return controls.Count - 1;
    }

    // A grid's shape: the override's columns and rows over the node's (its measured tracks kept when the columns are).
    private static GridSpec Grid(LayoutOverride l, LayoutNode node)
    {
        GridSpec g = node.Grid ?? new GridSpec(1, Math.Max(1, node.OrderedChildren.Count), []);
        int columns = l.Columns ?? g.Columns;
        return new GridSpec(l.Rows ?? g.Rows, columns, columns == g.Columns ? g.Tracks : []);
    }

    /// <summary>The px width of breakpoint <paramref name="name"/> (sm … xxl).</summary>
    public static int Width(string name, Breakpoints b) => name switch
    {
        "sm" => b.Sm,
        "md" => b.Md,
        "lg" => b.Lg,
        "xl" => b.Xl,
        "xxl" => b.Xxl,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "a breakpoint name: sm, md, lg, xl or xxl"),
    };
}
