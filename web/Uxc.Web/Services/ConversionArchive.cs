using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;
using Uxc.Web.Models;

namespace Uxc.Web.Services;

/// <summary>Where archived files go: a container and a path inside it.</summary>
public interface IArchiveStore
{
    /// <summary>Writes <paramref name="localPath"/> to <paramref name="container"/>/<paramref name="path"/>, replacing any earlier copy.</summary>
    Task UploadFileAsync(string container, string path, string localPath, string contentType, CancellationToken cancellation);

    /// <summary>Writes <paramref name="text"/> (UTF-8) to <paramref name="container"/>/<paramref name="path"/>, replacing any earlier copy.</summary>
    Task UploadTextAsync(string container, string path, string text, string contentType, CancellationToken cancellation);
}

/// <summary>
/// Azure Blob Storage. Authenticates with the connection string when one is configured, otherwise with
/// DefaultAzureCredential against <see cref="ArchiveOptions.AccountUrl"/> (managed identity in Azure, which needs the
/// <c>Storage Blob Data Contributor</c> role on the account). Containers are created on first use. Uploads overwrite,
/// so a retried archive leaves exactly one copy.
/// </summary>
public sealed class AzureBlobArchiveStore : IArchiveStore
{
    private readonly BlobServiceClient _service;
    private readonly Dictionary<string, BlobContainerClient> _containers = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Creates the store from configuration.</summary>
    public AzureBlobArchiveStore(IOptions<ArchiveOptions> options)
    {
        ArchiveOptions o = options.Value;
        _service = !string.IsNullOrWhiteSpace(o.ConnectionString)
            ? new BlobServiceClient(o.ConnectionString)
            : new BlobServiceClient(new Uri(o.AccountUrl), new DefaultAzureCredential());
    }

    /// <inheritdoc />
    public async Task UploadFileAsync(string container, string path, string localPath, string contentType, CancellationToken cancellation)
    {
        BlobClient blob = (await ContainerAsync(container, cancellation).ConfigureAwait(false)).GetBlobClient(path);
        await using FileStream file = new(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await blob.UploadAsync(file, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, cancellation).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UploadTextAsync(string container, string path, string text, string contentType, CancellationToken cancellation)
    {
        BlobClient blob = (await ContainerAsync(container, cancellation).ConfigureAwait(false)).GetBlobClient(path);
        using MemoryStream content = new(Encoding.UTF8.GetBytes(text));
        await blob.UploadAsync(content, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, cancellation).ConfigureAwait(false);
    }

    private async Task<BlobContainerClient> ContainerAsync(string name, CancellationToken cancellation)
    {
        await _lock.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            if (!_containers.TryGetValue(name, out BlobContainerClient? client))
            {
                client = _service.GetBlobContainerClient(name);
                await client.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellation).ConfigureAwait(false);
                _containers[name] = client;
            }

            return client;
        }
        finally
        {
            _lock.Release();
        }
    }
}

/// <summary>The same layout on local disk: <c>&lt;root&gt;/&lt;container&gt;/&lt;path&gt;</c> (development and tests).</summary>
public sealed class FileSystemArchiveStore(string root) : IArchiveStore
{
    /// <summary>Creates the store from configuration.</summary>
    public FileSystemArchiveStore(IOptions<ArchiveOptions> options, IOptions<StorageOptions> storage, IWebHostEnvironment environment)
        : this(Path.IsPathRooted(options.Value.LocalRoot)
            ? options.Value.LocalRoot
            : Path.Combine(JobStore.ResolveRoot(storage.Value.Root, environment.ContentRootPath), options.Value.LocalRoot))
    {
    }

    /// <summary>The archive root.</summary>
    public string Root { get; } = Path.GetFullPath(root);

    /// <inheritdoc />
    public Task UploadFileAsync(string container, string path, string localPath, string contentType, CancellationToken cancellation)
    {
        string target = Target(container, path);
        File.Copy(localPath, target, overwrite: true);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UploadTextAsync(string container, string path, string text, string contentType, CancellationToken cancellation) =>
        File.WriteAllTextAsync(Target(container, path), text, cancellation);

    private string Target(string container, string path)
    {
        string target = Path.GetFullPath(Path.Combine(Root, container, path));
        if (!target.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("The archive path leaves the archive root.", nameof(path));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        return target;
    }
}

/// <summary>Finished conversions waiting to be archived.</summary>
public sealed class ArchiveQueue
{
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>();

    /// <summary>Queues <paramref name="jobId"/> for archiving.</summary>
    public void Enqueue(string jobId) => _channel.Writer.TryWrite(jobId);

    /// <summary>The waiting jobs, as they arrive.</summary>
    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken cancellation) => _channel.Reader.ReadAllAsync(cancellation);
}

/// <summary>
/// Writes each finished conversion to the archive, in a folder per day (the conversion's completion date, UTC) and a
/// sub-folder per job:
/// <code>
/// failures/yyyy-MM-dd/&lt;jobId&gt;/                successful/yyyy-MM-dd/&lt;jobId&gt;/
///   mockup-&lt;original name&gt;   the upload            &lt;name&gt;-html.zip        the real HTML package
///   customer.json              who uploaded it         customer.json          who uploaded it
///   reasons.txt                why, readable           mockup-&lt;original name&gt; the upload
///   reasons.json               why, structured         summary.json           score, sizes, dates
///   uxc-result.json            uxc's JSON output       validation-report.json the fidelity report
///   uxc-stderr.txt             uxc's warnings/errors
///   validation-report.json     the fidelity report (when the page was rendered)
///   render.png                 the browser's screenshot (when there is one)
/// </code>
/// The marker (<c>reasons.json</c> / <c>summary.json</c>) is written last, so a folder that has it is complete.
/// </summary>
public sealed class ArchiveService(JobStore store, IArchiveStore archive, DeliveryService delivery, IOptions<ArchiveOptions> options, ILogger<ArchiveService> log)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The job's folder inside its container: <c>yyyy-MM-dd/&lt;jobId&gt;</c>.</summary>
    public static string Folder(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        DateTimeOffset day = (job.CompletedAt ?? job.UpdatedAt).ToUniversalTime();
        return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "/" + job.Id;
    }

    /// <summary>The name the original upload is archived under.</summary>
    public static string MockupName(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        string stem = new([.. Path.GetFileNameWithoutExtension(job.OriginalFileName).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-')]);
        stem = stem.Trim('-', '.');
        return "mockup-" + (stem.Length == 0 ? "upload" : stem) + Path.GetExtension(job.InputFileName);
    }

    /// <summary>Archives the job if it is converted and not archived yet. Throws when an upload fails (the worker retries).</summary>
    public async Task ArchiveAsync(string jobId, CancellationToken cancellation)
    {
        ArchiveOptions o = options.Value;
        ConversionJob? job = await store.GetAsync(jobId, cancellation).ConfigureAwait(false);
        if (!o.Enabled || job is null || !job.IsConverted || job.ArchivedAt is not null)
        {
            return;
        }

        string folder = Folder(job);
        string output = store.OutputDirectory(job.Id);
        string report = Path.Combine(output, "artifacts", "validation-report.json");
        string container;
        if (job.MetGuarantee)
        {
            container = o.SuccessfulContainer;
            string package = delivery.EnsurePackage(job);
            await archive.UploadFileAsync(container, $"{folder}/{DeliveryService.DeliverableName(job)}", package, "application/zip", cancellation).ConfigureAwait(false);
            await UploadMockupAsync(container, folder, job, cancellation).ConfigureAwait(false);
            await UploadCustomerAsync(container, folder, job, cancellation).ConfigureAwait(false);
            await UploadIfExistsAsync(container, $"{folder}/validation-report.json", report, "application/json", cancellation).ConfigureAwait(false);
            await archive.UploadTextAsync(container, $"{folder}/summary.json", JsonSerializer.Serialize(Record(job), Json), "application/json", cancellation).ConfigureAwait(false);
        }
        else
        {
            container = o.FailuresContainer;
            await UploadMockupAsync(container, folder, job, cancellation).ConfigureAwait(false);
            await UploadCustomerAsync(container, folder, job, cancellation).ConfigureAwait(false);
            await archive.UploadTextAsync(container, $"{folder}/reasons.txt", ReasonsText(job), "text/plain; charset=utf-8", cancellation).ConfigureAwait(false);
            await UploadIfExistsAsync(container, $"{folder}/uxc-result.json", Path.Combine(store.JobDirectory(job.Id), "uxc-stdout.json"), "application/json", cancellation).ConfigureAwait(false);
            await UploadIfExistsAsync(container, $"{folder}/uxc-stderr.txt", Path.Combine(store.JobDirectory(job.Id), "uxc-stderr.txt"), "text/plain; charset=utf-8", cancellation).ConfigureAwait(false);
            await UploadIfExistsAsync(container, $"{folder}/validation-report.json", report, "application/json", cancellation).ConfigureAwait(false);
            await UploadIfExistsAsync(container, $"{folder}/render.png", FidelityAssessor.PreviewPath(output), "image/png", cancellation).ConfigureAwait(false);
            await archive.UploadTextAsync(container, $"{folder}/reasons.json", JsonSerializer.Serialize(Record(job), Json), "application/json", cancellation).ConfigureAwait(false);
        }

        await store.UpdateAsync(job.Id, j =>
        {
            j.ArchivedAt = DateTimeOffset.UtcNow;
            j.ArchiveError = null;
            return true;
        }, cancellation).ConfigureAwait(false);
        log.LogInformation("Job {Job} archived to {Container}/{Folder}", job.Id, container, folder);
    }

    private Task UploadMockupAsync(string container, string folder, ConversionJob job, CancellationToken cancellation) =>
        archive.UploadFileAsync(container, $"{folder}/{MockupName(job)}", store.InputPath(job),
            job.InputFileName.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg", cancellation);

    private Task UploadCustomerAsync(string container, string folder, ConversionJob job, CancellationToken cancellation) =>
        archive.UploadTextAsync(container, $"{folder}/customer.json", JsonSerializer.Serialize(Customer(job), Json), "application/json", cancellation);

    /// <summary>The customer as archived (older jobs have only an email address).</summary>
    private static CustomerDetails Customer(ConversionJob job) => job.Customer ?? new CustomerDetails { Email = job.Email };

    private async Task UploadIfExistsAsync(string container, string path, string localPath, string contentType, CancellationToken cancellation)
    {
        if (File.Exists(localPath))
        {
            await archive.UploadFileAsync(container, path, localPath, contentType, cancellation).ConfigureAwait(false);
        }
    }

    private static object Record(ConversionJob job) => new
    {
        jobId = job.Id,
        outcome = job.MetGuarantee ? "successful" : job.State == JobState.Failed ? "conversionFailed" : "fidelityNotMet",
        state = job.State,
        email = job.Email,
        customer = Customer(job),
        originalFileName = job.OriginalFileName,
        width = job.Width,
        height = job.Height,
        visualSimilarity = job.VisualSimilarity,
        threshold = job.Threshold,
        uploadedAt = job.CreatedAt,
        completedAt = job.CompletedAt,
        reasons = job.MetGuarantee ? null : job.Reasons,
    };

    private static string ReasonsText(ConversionJob job)
    {
        StringBuilder s = new();
        CustomerDetails c = Customer(job);
        s.AppendLine(CultureInfo.InvariantCulture, $"Job:              {job.Id}");
        s.AppendLine(CultureInfo.InvariantCulture, $"Customer:         {c.Name} <{c.Email}>");
        if (c.Company is string company)
        {
            s.AppendLine(CultureInfo.InvariantCulture, $"Company:          {company}");
        }

        string address = string.Join(", ", c.AddressLines());
        if (address.Length > 0)
        {
            s.AppendLine(CultureInfo.InvariantCulture, $"Address:          {address}");
        }

        s.AppendLine(CultureInfo.InvariantCulture, $"Mock-up:          {job.OriginalFileName} ({job.Width} x {job.Height} px)");
        s.AppendLine(CultureInfo.InvariantCulture, $"Uploaded:         {job.CreatedAt:u}");
        s.AppendLine(CultureInfo.InvariantCulture, $"Completed:        {job.CompletedAt:u}");
        s.AppendLine(CultureInfo.InvariantCulture, $"Outcome:          {(job.State == JobState.Failed ? "conversion failed" : "fidelity below the guarantee")}");
        s.AppendLine(CultureInfo.InvariantCulture, $"Visual fidelity:  {(job.VisualSimilarity is double v ? FidelityAssessor.Percent(v) : "not measured")} (required {FidelityAssessor.Percent(job.Threshold)})");
        s.AppendLine();
        s.AppendLine("Reasons:");
        int n = 1;
        foreach (FidelityReason r in job.Reasons)
        {
            s.AppendLine(CultureInfo.InvariantCulture, $"{n++}. {r.Title}");
            s.AppendLine(CultureInfo.InvariantCulture, $"   {r.Detail}");
        }

        return s.ToString();
    }
}

/// <summary>Archives finished conversions, retrying failed uploads with growing delays up to <see cref="ArchiveOptions.MaxAttempts"/>.</summary>
public sealed class ArchiveWorker(ArchiveQueue queue, ArchiveService archive, JobStore store, IOptions<ArchiveOptions> options, ILogger<ArchiveWorker> log) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        await foreach (string id in queue.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await archive.ArchiveAsync(id, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                (ConversionJob? job, _) = await store.UpdateAsync(id, j =>
                {
                    j.ArchiveAttempts++;
                    j.ArchiveError = e.Message;
                    return true;
                }, stoppingToken).ConfigureAwait(false);
                int attempts = job?.ArchiveAttempts ?? int.MaxValue;
                log.LogError(e, "Archiving job {Job} failed (attempt {Attempt})", id, attempts);
                if (attempts < options.Value.MaxAttempts)
                {
                    _ = RetryLaterAsync(id, TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, attempts))), stoppingToken);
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
            // shutting down: unarchived jobs are re-queued on the next start
        }
    }
}
