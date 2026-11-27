using System.Globalization;
using System.IO.Compression;
using System.Net;
using Microsoft.Extensions.Options;
using Uxc.Web.Models;

namespace Uxc.Web.Services;

/// <summary>
/// Packages a paid job's output as a zip and emails it to the customer: attached when it is small enough, otherwise as a
/// download link. Delivery happens only for <see cref="JobState.Paid"/> jobs and is recorded, so it is never sent twice.
/// </summary>
public sealed class DeliveryService(
    JobStore store,
    IEmailSender email,
    IOptions<EmailOptions> emailOptions,
    IOptions<PortalOptions> portal,
    IOptions<PricingOptions> pricing,
    ILogger<DeliveryService> log)
{
    /// <summary>The deliverable's file name as the customer sees it.</summary>
    public static string DeliverableName(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        string stem = new([.. Path.GetFileNameWithoutExtension(job.OriginalFileName).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-')]);
        return (stem.Trim('-').Length == 0 ? "mockup" : stem.Trim('-')) + "-html.zip";
    }

    private readonly Lock _packaging = new();

    /// <summary>The package's list of manual fixes, for a conversion bought below the guarantee.</summary>
    public const string FixesFileName = "MANUAL-FIXES.txt";

    /// <summary>The hand fixes still needed to bring <paramref name="job"/>'s page to the mock-up.</summary>
    public IReadOnlyList<ManualFix> Fixes(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return ManualFixes.Build(store.OutputDirectory(job.Id), Path.Combine(store.JobDirectory(job.Id), "uxc-stdout.json"));
    }

    private static string FixesIntro(ConversionJob job) =>
        $"This page measured {(job.VisualSimilarity is double s ? FidelityAssessor.Percent(s) : "below the guarantee")} against your mock-up, below the "
        + $"{ConversionOptions.Label(job.Threshold > 0 ? job.Threshold : ConversionOptions.GuaranteedMinimum)} guarantee, and you chose to buy it as it is. "
        + "These are the changes still needed to make it match the mock-up, most important first:";

    /// <summary>The job's zip, built on first use (the archive, delivery and download may ask at the same time).</summary>
    public string EnsurePackage(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        lock (_packaging)
        {
            return BuildPackage(job);
        }
    }

    private string BuildPackage(ConversionJob job)
    {
        string zip = store.DeliverablePath(job.Id);
        if (File.Exists(zip))
        {
            return zip;
        }

        string output = store.OutputDirectory(job.Id);
        string temp = zip + ".tmp";
        using (FileStream file = new(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (ZipArchive archive = new(file, ZipArchiveMode.Create))
        {
            foreach (string path in Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                string name = "html/" + Path.GetRelativePath(output, path).Replace('\\', '/');
                archive.CreateEntryFromFile(path, name, CompressionLevel.Optimal);
            }

            ZipArchiveEntry readme = archive.CreateEntry("README.txt");
            using (StreamWriter writer = new(readme.Open()))
            {
                writer.Write(Readme(job));
            }

            if (job.BoughtBelowGuarantee)
            {
                using StreamWriter fixes = new(archive.CreateEntry(FixesFileName).Open());
                fixes.Write(ManualFixes.ToText(Fixes(job), FixesIntro(job)));
            }
        }

        File.Move(temp, zip, overwrite: true);
        return zip;
    }

    /// <summary>Delivers the job if it is paid and not yet delivered. Throws when the email could not be sent.</summary>
    public async Task DeliverAsync(string jobId, CancellationToken cancellation)
    {
        ConversionJob? job = await store.GetAsync(jobId, cancellation).ConfigureAwait(false);
        if (job is null || job.State != JobState.Paid)
        {
            return;
        }

        string zip = EnsurePackage(job);
        long size = new FileInfo(zip).Length;
        PortalOptions p = portal.Value;
        string? link = string.IsNullOrWhiteSpace(p.PublicBaseUrl) ? null : $"{p.PublicBaseUrl.TrimEnd('/')}/jobs/{job.Id}/download";
        bool attach = size <= emailOptions.Value.EffectiveMaxAttachmentBytes || link is null;

        string similarity = job.VisualSimilarity is double s ? FidelityAssessor.Percent(s) : "—";
        IReadOnlyList<ManualFix> fixes = job.BoughtBelowGuarantee ? Fixes(job) : [];
        string fixesText = fixes.Count == 0 ? string.Empty
            : Environment.NewLine + ManualFixes.ToText(fixes, "MANUAL FIXES. " + FixesIntro(job)) + $"The same list is in {FixesFileName} inside the package." + Environment.NewLine;
        string fixesHtml = fixes.Count == 0 ? string.Empty
            : $"<h3>Manual fixes</h3><p>{E(FixesIntro(job))}</p>{ManualFixes.ToHtml(fixes)}<p>{E(ManualFixes.Footer)} The same list is in <code>{FixesFileName}</code> inside the package.</p>";
        string paid = job.AmountMinorUnits is int a && job.Currency is string c
            ? string.Create(CultureInfo.InvariantCulture, $"{c} {a / 100m:0.00}")
            : pricing.Value.For(job.Customer?.Country).Display;
        string text =
            $"""
            Hello {job.Customer?.Name ?? "there"},

            Thank you for your purchase. Your mock-up "{job.OriginalFileName}" has been converted to HTML.

            Measured fidelity: {similarity}
            Amount paid: {paid}
            Payment reference: {job.PaymentId}

            {(attach ? "The HTML package is attached to this email." : $"The HTML package is too large to attach. Download it here: {link}")}
            {(attach && link is not null ? $"You can also download it here: {link}" : string.Empty)}

            Unzip it and serve the "html" folder over HTTP (for example: python -m http.server -d html) to view the page.
            The README.txt inside explains what each file is.
            {fixesText}
            Questions? Write to {p.SupportEmail}.

            {p.BrandName}
            """;
        string html =
            $"""
            <p>Hello {E(job.Customer?.Name ?? "there")},</p>
            <p>Thank you for your purchase. Your mock-up <strong>{E(job.OriginalFileName)}</strong> has been converted to HTML.</p>
            <table cellpadding="4">
              <tr><td>Measured fidelity</td><td><strong>{E(similarity)}</strong></td></tr>
              <tr><td>Amount paid</td><td>{E(paid)}</td></tr>
              <tr><td>Payment reference</td><td>{E(job.PaymentId ?? string.Empty)}</td></tr>
            </table>
            <p>{(attach ? "The HTML package is attached to this email." : $"The HTML package is too large to attach. <a href=\"{E(link!)}\">Download it here</a>.")}
            {(attach && link is not null ? $" You can also <a href=\"{E(link)}\">download it here</a>." : string.Empty)}</p>
            <p>Unzip it and serve the <code>html</code> folder over HTTP (for example <code>python -m http.server -d html</code>) to view the page.</p>
            {fixesHtml}
            <p>Questions? Write to <a href="mailto:{E(p.SupportEmail)}">{E(p.SupportEmail)}</a>.</p>
            <p>{E(p.BrandName)}</p>
            """;

        await email.SendAsync(new EmailMessage(
            job.Email,
            $"Your HTML conversion is ready — {job.OriginalFileName}",
            text,
            html,
            attach ? zip : null,
            DeliverableName(job),
            ReplyTo: p.SupportEmail), cancellation).ConfigureAwait(false);

        await store.UpdateAsync(job.Id, j =>
        {
            if (j.State != JobState.Paid)
            {
                return false;
            }

            j.State = JobState.Delivered;
            j.DeliveredAt = DateTimeOffset.UtcNow;
            j.DeliveryError = null;
            return true;
        }, cancellation).ConfigureAwait(false);
        log.LogInformation("Job {Job} delivered ({Bytes} bytes, attached: {Attached})", job.Id, size, attach);
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);

    private string Readme(ConversionJob job) =>
        $"""
        {portal.Value.BrandName} — HTML conversion of "{job.OriginalFileName}"
        Measured fidelity: {(job.VisualSimilarity is double s ? FidelityAssessor.Percent(s) : "—")}

        html/index.html            the generated page (semantic Bootstrap 5.3 HTML)
        html/styles/               the stylesheet measured from your mock-up
        html/assets/               images cropped from your mock-up (photos, icons that had no glyph)
        html/vendor/               Bootstrap and fonts, bundled so the page works offline
        html/reports/index.html    readable reports: the fidelity report and the source map
        html/artifacts/            the validation report, the source map and the browser screenshots
        {(job.BoughtBelowGuarantee ? $"{FixesFileName,-27}the changes still needed to match the mock-up (bought below the guarantee)" : string.Empty)}

        View the page over HTTP rather than by opening the file: the bundled Bootstrap is integrity-pinned, and
        browsers drop it under file://. For example:  python -m http.server -d html   then open http://localhost:8000
        """;
}

/// <summary>Emails paid jobs, retrying failures with growing delays up to <see cref="EmailOptions.MaxDeliveryAttempts"/>.</summary>
public sealed class DeliveryWorker(DeliveryQueue queue, DeliveryService delivery, JobStore store, IOptions<EmailOptions> options, ILogger<DeliveryWorker> log) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (string id in queue.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await delivery.DeliverAsync(id, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                (ConversionJob? job, _) = await store.UpdateAsync(id, j =>
                {
                    j.DeliveryAttempts++;
                    j.DeliveryError = e.Message;
                    return true;
                }, stoppingToken).ConfigureAwait(false);
                int attempts = job?.DeliveryAttempts ?? int.MaxValue;
                log.LogError(e, "Delivery of job {Job} failed (attempt {Attempt})", id, attempts);
                if (attempts < options.Value.MaxDeliveryAttempts)
                {
                    TimeSpan wait = TimeSpan.FromMinutes(Math.Min(30, Math.Pow(2, attempts)));
                    _ = RetryLaterAsync(id, wait, stoppingToken);
                }
            }
        }
    }

    private async Task RetryLaterAsync(string id, TimeSpan wait, CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(wait, cancellation).ConfigureAwait(false);
            queue.Enqueue(id);
        }
        catch (OperationCanceledException)
        {
            // shutting down: a Paid job is re-queued on the next start
        }
    }
}

/// <summary>Deletes jobs (uploads, outputs and deliverables) older than <see cref="StorageOptions.RetentionDays"/>, hourly.</summary>
public sealed class RetentionWorker(JobStore store, IOptions<StorageOptions> options, IOptions<ArchiveOptions> archive, TimeProvider clock, ILogger<RetentionWorker> log) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromHours(1), clock);
        do
        {
            try
            {
                await SweepAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Retention sweep failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>Deletes the expired jobs now.</summary>
    public async Task SweepAsync(CancellationToken cancellation)
    {
        DateTimeOffset cutoff = clock.GetUtcNow() - TimeSpan.FromDays(Math.Max(1, options.Value.RetentionDays));
        foreach (string id in store.AllIds().ToList())
        {
            ConversionJob? job = await store.GetAsync(id, cancellation).ConfigureAwait(false);
            bool busy = job?.State is JobState.Queued or JobState.Converting or JobState.Paid;
            bool unarchived = archive.Value.Enabled && job is { IsConverted: true, ArchivedAt: null };   // never lose a job the archive does not hold yet
            if (unarchived && job!.UpdatedAt < cutoff)
            {
                log.LogWarning("Keeping expired job {Job}: it is not archived yet ({Error})", id, job.ArchiveError);
            }

            busy |= unarchived;
            if (job is not null && job.UpdatedAt < cutoff && !busy)
            {
                await store.DeleteAsync(id, cancellation).ConfigureAwait(false);
                log.LogInformation("Deleted expired job {Job}", id);
            }
        }
    }
}
