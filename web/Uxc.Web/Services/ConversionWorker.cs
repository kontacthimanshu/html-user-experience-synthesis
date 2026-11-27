using Microsoft.Extensions.Options;
using Uxc.Web.Models;

namespace Uxc.Web.Services;

/// <summary>
/// Runs queued conversions, <see cref="ConversionOptions.MaxConcurrent"/> at a time, and records each verdict:
/// <see cref="JobState.AwaitingPayment"/> when the guarantee is met, otherwise <see cref="JobState.FidelityNotMet"/> or
/// <see cref="JobState.Failed"/> with the reasons. On start it re-queues work interrupted by a restart.
/// </summary>
public sealed class ConversionWorker(
    ConversionQueue queue,
    DeliveryQueue delivery,
    ArchiveQueue archive,
    JobStore store,
    IMockupConverter converter,
    IOptions<ConversionOptions> options,
    ILogger<ConversionWorker> log) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverAsync(stoppingToken).ConfigureAwait(false);
        int workers = Math.Max(1, options.Value.MaxConcurrent);
        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => ConsumeAsync(stoppingToken))).ConfigureAwait(false);
    }

    /// <summary>Converts one job and records its verdict (public for tests).</summary>
    public async Task ProcessAsync(string jobId, CancellationToken cancellation)
    {
        double threshold = Math.Clamp(options.Value.FidelityThreshold, ConversionOptions.GuaranteedMinimum, ConversionOptions.GuaranteedMaximum);
        (ConversionJob? job, bool started) = await store.UpdateAsync(jobId, j =>
        {
            if (j.State != JobState.Queued)
            {
                return false;   // already taken by another converter, or finished: a job queued twice runs once
            }

            j.State = JobState.Converting;
            j.Threshold = threshold;
            j.StartedAt = DateTimeOffset.UtcNow;
            return true;
        }, cancellation).ConfigureAwait(false);
        if (job is null || !started)
        {
            return;
        }

        string output = store.OutputDirectory(job.Id);
        if (Directory.Exists(output))
        {
            Directory.Delete(output, recursive: true);   // a run interrupted by a restart starts again from scratch
        }

        ConversionOutcome outcome;
        try
        {
            outcome = await converter.ConvertAsync(store.InputPath(job), output, threshold, cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;   // shutting down: the job stays Converting and is re-queued on the next start
        }
        catch (Exception e)
        {
            log.LogError(e, "Conversion of job {Job} threw", job.Id);
            outcome = new ConversionOutcome(6, string.Empty, e.Message);
        }

        // Kept beside the job for the failures archive (uxc's JSON verdict and its warnings or errors).
        await File.WriteAllTextAsync(Path.Combine(store.JobDirectory(job.Id), "uxc-stdout.json"), outcome.Stdout, CancellationToken.None).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(store.JobDirectory(job.Id), "uxc-stderr.txt"), outcome.Stderr, CancellationToken.None).ConfigureAwait(false);

        FidelityVerdict verdict = FidelityAssessor.Assess(outcome, output, threshold);
        if (!verdict.Guaranteed)
        {
            log.LogInformation("Job {Job}: guarantee not met (exit {Code}, similarity {Similarity}); stderr: {Stderr}",
                job.Id, outcome.ExitCode, verdict.Similarity, Tail(outcome.Stderr));
        }

        await store.UpdateAsync(job.Id, j =>
        {
            j.VisualSimilarity = verdict.Similarity;
            j.HasPreview = verdict.HasPreview;
            j.Reasons = [.. verdict.Reasons];
            j.State = verdict.Guaranteed ? JobState.AwaitingPayment : verdict.ConversionFailed ? JobState.Failed : JobState.FidelityNotMet;
            j.CompletedAt = DateTimeOffset.UtcNow;
            return true;
        }, cancellation).ConfigureAwait(false);
        archive.Enqueue(job.Id);
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        await foreach (string id in queue.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await ProcessAsync(id, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                log.LogError(e, "Job {Job} could not be processed", id);
            }
        }
    }

    private async Task RecoverAsync(CancellationToken cancellation)
    {
        foreach (string id in store.AllIds().ToList())
        {
            try
            {
                await RecoverAsync(id, cancellation).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                log.LogError(e, "Job {Job} could not be recovered", id);   // one unreadable job must not stop the converter
            }
        }
    }

    private async Task RecoverAsync(string id, CancellationToken cancellation)
    {
        // A conversion interrupted by the restart starts again: back to Queued, so that ProcessAsync takes it.
        (ConversionJob? job, bool interrupted) = await store.UpdateAsync(id, j =>
        {
            if (j.State != JobState.Converting)
            {
                return false;
            }

            j.State = JobState.Queued;
            return true;
        }, cancellation).ConfigureAwait(false);

        if (job is { IsConverted: true, ArchivedAt: null })
        {
            archive.Enqueue(id);   // the archive upload was interrupted, or failed before the restart
        }

        switch (job?.State)
        {
            case JobState.Queued when interrupted || !UploadedSinceStart(job):
                await queue.EnqueueAsync(id, cancellation).ConfigureAwait(false);
                break;
            case JobState.Paid:
                delivery.Enqueue(id);
                break;
        }

        bool UploadedSinceStart(ConversionJob j) => j.CreatedAt >= _started;   // the upload queued those itself
    }

    private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;

    private static string Tail(string text) => text.Length <= 2000 ? text : text[^2000..];
}
