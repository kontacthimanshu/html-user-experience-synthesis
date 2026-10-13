using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Uxc.Testing;

namespace Uxc.Architecture.Tests;

// Architecture tests (tasks.md T048; plan.md Structure Decision; constitution gates V and VIII): references point
// downward, the intermediate representations know nothing of generation, rendering or validation, layout never reads
// control types, the IR carries no Bootstrap or HTML vocabulary, and generation never reaches into rendering or
// validation. Checked twice: on the project files (the declared graph) and on the compiled assemblies' metadata (what
// the code actually uses).
public sealed partial class ArchitectureTests
{
    // plan.md: Core → Ingestion → Primitives → Vom → Spatial → Text → Grammar → Containers → Layout → Semantic
    // → Generation.{Bootstrap, Html, Css} → Rendering → Validation → Correction → Cli. Within generation, Bootstrap
    // composes Html and Css, so it ranks just above them. Diagnostics may read every layer; only Cli depends on it.
    private static readonly Dictionary<string, double> Rank = new(StringComparer.Ordinal)
    {
        ["Uxc.Core"] = 0, ["Uxc.Ingestion"] = 1, ["Uxc.Primitives"] = 2, ["Uxc.Vom"] = 3, ["Uxc.Spatial"] = 4,
        ["Uxc.Text"] = 5, ["Uxc.Grammar"] = 6, ["Uxc.Containers"] = 7, ["Uxc.Layout"] = 8, ["Uxc.Semantic"] = 9,
        ["Uxc.Generation.Html"] = 10, ["Uxc.Generation.Css"] = 10, ["Uxc.Generation.Bootstrap"] = 10.5,
        ["Uxc.Rendering"] = 11, ["Uxc.Validation"] = 12, ["Uxc.Correction"] = 13, ["Uxc.Diagnostics"] = 14, ["Uxc.Cli"] = 15,
    };

    // The intermediate representations (gate VIII): framework-neutral, upstream of generation.
    private static readonly string[] Ir = ["Uxc.Vom", "Uxc.Spatial", "Uxc.Grammar", "Uxc.Containers", "Uxc.Layout", "Uxc.Semantic"];

    private static readonly string[] Generation = ["Uxc.Generation.Bootstrap", "Uxc.Generation.Html", "Uxc.Generation.Css"];

    private static readonly string[] Downstream = ["Uxc.Generation.Bootstrap", "Uxc.Generation.Html", "Uxc.Generation.Css", "Uxc.Rendering", "Uxc.Validation"];

    private static readonly Lazy<Dictionary<string, string[]>> Projects = new(() =>
        Directory.EnumerateFiles(Path.Combine(TestPaths.RepositoryRoot, "src"), "*.csproj", SearchOption.AllDirectories)
            .ToDictionary(
                p => Path.GetFileNameWithoutExtension(p),
                p => XDocument.Load(p).Descendants("ProjectReference")
                    .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/')))
                    .Where(n => n.StartsWith("Uxc.", StringComparison.Ordinal))
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.Ordinal));

    // A project's assembly file: its declared AssemblyName (the CLI builds as uxc.dll), else the project name.
    private static readonly Lazy<Dictionary<string, string>> AssemblyNames = new(() =>
        Directory.EnumerateFiles(Path.Combine(TestPaths.RepositoryRoot, "src"), "*.csproj", SearchOption.AllDirectories)
            .ToDictionary(
                p => Path.GetFileNameWithoutExtension(p),
                p => XDocument.Load(p).Descendants("AssemblyName").FirstOrDefault()?.Value ?? Path.GetFileNameWithoutExtension(p),
                StringComparer.Ordinal));

    private static string AssemblyPath(string project) => Path.Combine(AppContext.BaseDirectory, AssemblyNames.Value[project] + ".dll");

    // The uxc assemblies an assembly's metadata references directly.
    private static readonly Lazy<Dictionary<string, string[]>> AssemblyRefs = new(() => Rank.Keys.ToDictionary(
        n => n,
        n => Read(n, r => r.AssemblyReferences.Select(h => r.GetString(r.GetAssemblyReference(h).Name))
            .Where(a => a.StartsWith("Uxc.", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray()),
        StringComparer.Ordinal));

    private static T Read<T>(string assembly, Func<MetadataReader, T> read)
    {
        using FileStream stream = File.OpenRead(AssemblyPath(assembly));
        using PEReader pe = new(stream);
        return read(pe.GetMetadataReader());
    }

    private static HashSet<string> Closure(string start, IReadOnlyDictionary<string, string[]> graph)
    {
        HashSet<string> seen = [];
        Stack<string> todo = new([start]);
        while (todo.TryPop(out string? n))
        {
            foreach (string next in graph.GetValueOrDefault(n, []))
            {
                if (seen.Add(next))
                {
                    todo.Push(next);
                }
            }
        }

        return seen;
    }

    public static TheoryData<string> AllProjects() => [.. Rank.Keys];

    public static TheoryData<string> IrProjects() => [.. Ir];

    public static TheoryData<string> GenerationProjects() => [.. Generation];

    // ---- Downward references ---------------------------------------------------------------------------------

    [Fact]
    public void Every_source_project_has_a_place_in_the_layer_order()
    {
        Assert.Equal(Rank.Keys.Order(StringComparer.Ordinal), Projects.Value.Keys.Order(StringComparer.Ordinal));
        Assert.All(Rank.Keys, n => Assert.True(File.Exists(AssemblyPath(n)), $"{n}.dll was not built next to the tests"));
    }

    [Theory]
    [MemberData(nameof(AllProjects))]
    public void Project_references_point_downward(string project)
    {
        foreach (string target in Projects.Value[project])
        {
            Assert.True(Rank[target] < Rank[project], $"{project} (layer {Rank[project]}) references {target} (layer {Rank[target]}): references must point downward");
        }
    }

    [Theory]
    [MemberData(nameof(AllProjects))]
    public void Compiled_references_point_downward_too(string assembly)
    {
        foreach (string target in AssemblyRefs.Value[assembly])
        {
            Assert.True(Rank.ContainsKey(target), $"{assembly} references the unknown uxc assembly {target}");
            Assert.True(Rank[target] < Rank[assembly], $"{assembly} uses {target}, which is not below it");
        }
    }

    [Fact]
    public void Only_the_cli_depends_on_diagnostics()
    {
        Assert.Equal(["Uxc.Cli"], Projects.Value.Where(p => p.Value.Contains("Uxc.Diagnostics")).Select(p => p.Key));
        // The compiler drops references nothing uses, so compiled code may not reference it at all yet.
        Assert.Empty(AssemblyRefs.Value.Where(p => p.Key != "Uxc.Cli" && p.Value.Contains("Uxc.Diagnostics")).Select(p => p.Key));
    }

    // ---- IR neutrality (gate VIII) ---------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(IrProjects))]
    public void Ir_assemblies_reach_no_generation_rendering_or_validation_assembly(string ir)
    {
        Assert.Empty(Closure(ir, Projects.Value).Intersect(Downstream));
        Assert.Empty(Closure(ir, AssemblyRefs.Value).Intersect(Downstream));
    }

    [Theory]
    [MemberData(nameof(GenerationProjects))]
    public void Generation_reaches_neither_rendering_nor_validation(string generation)
    {
        // Results generation needs, such as text-effect reproducibility, reach it only through the semantic model (R-021).
        string[] forbidden = ["Uxc.Rendering", "Uxc.Validation"];
        Assert.Empty(Closure(generation, Projects.Value).Intersect(forbidden));
        Assert.Empty(Closure(generation, AssemblyRefs.Value).Intersect(forbidden));
    }

    // ---- Layout independence (gate V, FR-081) ----------------------------------------------------------------

    [Fact]
    public void Layout_never_references_semantic_control_types()
    {
        (string[] types, string[] members) = Read("Uxc.Layout", r =>
        {
            string Name(EntityHandle h) => h.Kind switch
            {
                HandleKind.TypeReference => $"{r.GetString(r.GetTypeReference((TypeReferenceHandle)h).Namespace)}.{r.GetString(r.GetTypeReference((TypeReferenceHandle)h).Name)}",
                HandleKind.TypeDefinition => $"{r.GetString(r.GetTypeDefinition((TypeDefinitionHandle)h).Namespace)}.{r.GetString(r.GetTypeDefinition((TypeDefinitionHandle)h).Name)}",
                _ => string.Empty,
            };

            string[] typeRefs = [.. r.TypeReferences.Select(h => Name(h))];
            string[] memberRefs = [.. r.MemberReferences.Select(h => r.GetMemberReference(h)).Select(m => $"{Name(m.Parent)}::{r.GetString(m.Name)}")];
            return (typeRefs, memberRefs);
        });

        Assert.DoesNotContain(types, t => t.StartsWith("Uxc.Semantic.", StringComparison.Ordinal));
        Assert.DoesNotContain(members, m => m.StartsWith("Uxc.Semantic.Model.SemanticControl::", StringComparison.Ordinal));
        Assert.DoesNotContain(types, t => t is "Uxc.Semantic.Model.SemanticControl" or "Uxc.Semantic.Model.ControlType");
        Assert.DoesNotContain("Uxc.Semantic", AssemblyRefs.Value["Uxc.Layout"]);
    }

    [Fact]
    public void The_names_the_layout_scan_looks_for_exist()
    {
        // The names the layout scan looks for must be the real ones, or it would pass vacuously after a rename.
        string[] defined = Read("Uxc.Semantic", r => r.TypeDefinitions
            .Select(h => r.GetTypeDefinition(h))
            .Select(t => $"{r.GetString(t.Namespace)}.{r.GetString(t.Name)}").ToArray());

        Assert.Contains("Uxc.Semantic.Model.SemanticControl", defined);
        Assert.Contains("Uxc.Semantic.Model.ControlType", defined);
    }

    // ---- No Bootstrap or HTML vocabulary in the IR (SC-008, FR-121) -------------------------------------------

    [GeneratedRegex(@"(?<![A-Za-z0-9-])btn(?![A-Za-z0-9])|form-control|(?<![A-Za-z0-9-])col-|<\s*/?\s*(a|abbr|article|aside|body|br|button|div|fieldset|footer|form|h[1-6]|head|header|hr|html|i|img|input|label|legend|li|main|nav|ol|option|p|section|select|span|table|tbody|td|textarea|th|thead|tr|ul)(?=[\s>/])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FrameworkVocabulary();

    private static string[] UserStrings(string assembly) => Read(assembly, r =>
    {
        List<string> strings = [];
        for (UserStringHandle h = MetadataTokens.UserStringHandle(1); !h.IsNil; h = r.GetNextHandle(h))
        {
            strings.Add(r.GetUserString(h));
        }

        return strings.ToArray();
    });

    [Theory]
    [MemberData(nameof(IrProjects))]
    public void Ir_string_literals_contain_no_bootstrap_classes_or_html_tags(string ir)
    {
        string[] offending = [.. UserStrings(ir).Where(s => FrameworkVocabulary().IsMatch(s))];

        Assert.True(offending.Length == 0, $"{ir} has framework vocabulary in string literals: {string.Join(" | ", offending)}");
    }

    [Theory]
    [InlineData("btn btn-primary", true)]
    [InlineData("form-control", true)]
    [InlineData("col-md-6", true)]
    [InlineData("<div class=\"x\">", true)]
    [InlineData("</span>", true)]
    [InlineData("<input/>", true)]
    [InlineData("0 < probable < confirmed ≤ 1", false)]
    [InlineData("button", false)]
    [InlineData("multi-column layout", false)]
    [InlineData("selectIndicatorRight", false)]
    [InlineData("<id>.rule.json", false)]
    public void The_vocabulary_scan_flags_framework_strings_only(string literal, bool flagged)
    {
        Assert.Equal(flagged, FrameworkVocabulary().IsMatch(literal));
    }

    [Fact]
    public void The_user_string_scan_reads_real_literals()
    {
        Assert.Contains(UserStrings("Uxc.Grammar"), s => s.Contains("rectangleLike", StringComparison.Ordinal));
    }
}
