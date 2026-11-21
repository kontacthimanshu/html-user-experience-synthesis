using Uxc.Cli.Pipeline;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Testing;
using Uxc.Text.Effects;
using Uxc.Validation;

namespace Uxc.Cli.Tests.Pipeline;

// The text-effect stages of CompilePipeline (tasks.md T189; FR-214, SC-027, research R-021) on the styled-text gallery, through
// the real stages and the pinned browser: detection runs with the semantic model; one textEffectVerification stage, between
// semantic and generate, settles every effect; each effect that could not be reproduced carries a reason and is listed in the
// validation report's textEffectFallbacks, and nothing else is. Without validation there is no browser: no verification
// stage, the effects stand as detected (but those a whole raster crop already shows), and a note says so. (A page without
// effects skips the stage: CompilePipelineTests.)
[Trait("Story", "US15")]
public sealed class TextEffectStagesTests : IDisposable
{
    private static readonly string Gallery = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "styled-text-gallery", "mockup.png");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-effects-" + Guid.NewGuid().ToString("N"));

    public TextEffectStagesTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task<CompileResult> Compile(string name, bool validate = true) =>
        new CompilePipeline().RunAsync(new CompileOptions { Internals = true, Input = Gallery, Out = Path.Combine(_root, name), Validate = validate });

    [Fact]
    public async Task One_verification_stage_settles_every_effect_and_the_report_lists_each_one_not_reproduced()
    {
        CompileResult r = await Compile("validated");
        string[] stages = [.. r.Manifest.Stages.Select(s => s.Name)];
        int at = Array.IndexOf(stages, "textEffectVerification");
        Assert.True(at > 0, "stages: " + string.Join(", ", stages));
        Assert.Equal(("fontVerification", "generate"), (stages[at - 1], stages[at + 1]));   // fonts verified first, from `semantic`
        Assert.Equal("semantic", stages[at - 2]);
        Assert.Single(stages, s => s == "textEffectVerification");

        SemanticUiModel model = ArtifactSerializer.ReadFile(Artifacts.SemanticModel, Path.Combine(r.OutDirectory, "artifacts")).Payload;
        SemanticControl[] withEffects = [.. model.Controls.Where(c => c.TextEffects.All().Any())];
        Assert.NotEmpty(withEffects);

        (string Id, string Effect)[] expected = [.. withEffects.SelectMany(c => c.TextEffects.All().Where(e => !e.CssReproducible)
            .Select(e => (c.Id.ToString(), TextEffectVerifier.Name(e))))];
        Assert.Equal(expected.Order(), r.Report.TextEffectFallbacks.Select(f => (f.SemanticId.ToString(), f.Effect)).Order());
        Assert.All(r.Report.TextEffectFallbacks, f => Assert.False(string.IsNullOrWhiteSpace(f.FallbackReason)));
        Assert.All(withEffects.Where(c => c.TextEffects.RasterPreserved), c => Assert.NotNull(c.TextEffects.FallbackReason));
        Assert.All(withEffects.Where(c => !c.TextEffects.RasterPreserved), c => Assert.Null(c.TextEffects.FallbackReason));
    }

    [Fact]
    public async Task Without_validation_the_effects_stand_unverified_and_a_note_says_so()
    {
        CompileResult r = await Compile("unvalidated", validate: false);

        Assert.DoesNotContain(r.Manifest.Stages, s => s.Name == "textEffectVerification");
        Assert.Contains(r.Notes, n => n.StartsWith("text effects were detected but not verified", StringComparison.Ordinal));
        SemanticUiModel model = ArtifactSerializer.ReadFile(Artifacts.SemanticModel, Path.Combine(r.OutDirectory, "artifacts")).Payload;
        Assert.Contains(model.Controls, c => c.TextEffects.All().Any(e => e is not UppercaseEffect));

        // Unverified, nothing fails verification; only controls the raster plan crops whole (text OCR could not read, with an
        // underline or an outline) are reported, their effects shown by the crop (T190), and each is raster-preserved.
        Assert.NotEmpty(r.Report.TextEffectFallbacks);
        Assert.All(r.Report.TextEffectFallbacks, f =>
        {
            Assert.Equal("the region is preserved as a raster crop", f.FallbackReason);
            Assert.True(model.Controls.Single(c => c.Id == f.SemanticId).TextEffects.RasterPreserved);
        });
    }
}
