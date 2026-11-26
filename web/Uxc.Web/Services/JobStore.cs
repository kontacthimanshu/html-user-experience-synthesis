using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Uxc.Web.Models;

namespace Uxc.Web.Services;

/// <summary>
/// Keeps jobs on disk: <c>&lt;root&gt;/jobs/&lt;id&gt;/job.json</c> beside the upload (<c>input.*</c>), the uxc output
/// (<c>output/</c>) and the deliverable (<c>deliverable.zip</c>); <c>&lt;root&gt;/orders/&lt;orderId&gt;</c> maps a Razorpay
/// order back to its job. A file store keeps the portal free of a database while surviving restarts.
/// </summary>
/// <remarks>
/// Every path is built from a validated job id (<see cref="IsValidId"/>), never from customer input. Writes are atomic
/// (temp file then move) and serialised by one lock, which is ample for a converter that runs a few jobs at a time.
/// </remarks>
public sealed partial class JobStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly TimeProvider _clock;

    /// <summary>Creates the store under <paramref name="root"/>.</summary>
    public JobStore(string root, TimeProvider clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
        _clock = clock;
        Directory.CreateDirectory(JobsRoot);
        Directory.CreateDirectory(OrdersRoot);
    }

    /// <summary>Creates the store from configuration.</summary>
    public JobStore(IOptions<StorageOptions> options, IWebHostEnvironment environment, TimeProvider clock)
        : this(ResolveRoot(options.Value.Root, environment.ContentRootPath), clock)
    {
    }

    /// <summary>The storage root.</summary>
    public string Root { get; }

    private string JobsRoot => Path.Combine(Root, "jobs");

    private string OrdersRoot => Path.Combine(Root, "orders");

    /// <summary>The storage root for <paramref name="configured"/> (absolute, or relative to <paramref name="contentRoot"/>).</summary>
    public static string ResolveRoot(string configured, string contentRoot) =>
        Path.IsPathRooted(configured) ? configured : Path.GetFullPath(Path.Combine(contentRoot, configured));

    /// <summary>True when <paramref name="id"/> has the shape of a job id.</summary>
    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    /// <summary>A new unguessable job id (128 random bits).</summary>
    public static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>The job's directory.</summary>
    public string JobDirectory(string id) => Path.Combine(JobsRoot, Checked(id));

    /// <summary>Where uxc writes the job's output.</summary>
    public string OutputDirectory(string id) => Path.Combine(JobDirectory(id), "output");

    /// <summary>The packaged deliverable.</summary>
    public string DeliverablePath(string id) => Path.Combine(JobDirectory(id), "deliverable.zip");

    /// <summary>The stored upload of <paramref name="job"/>.</summary>
    public string InputPath(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return Path.Combine(JobDirectory(job.Id), job.InputFileName);
    }

    /// <summary>Stores an accepted upload and creates its job.</summary>
    public async Task<ConversionJob> CreateAsync(CustomerDetails customer, string originalFileName, ImageCheck image, Stream content, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(content);
        string id = NewId();
        Directory.CreateDirectory(JobDirectory(id));
        DateTimeOffset now = _clock.GetUtcNow();
        ConversionJob job = new()
        {
            Id = id,
            Email = customer.Email ?? throw new ArgumentException("The customer has no email address.", nameof(customer)),
            Customer = customer,
            OriginalFileName = DisplayName(originalFileName),
            InputFileName = "input" + image.Extension,
            Width = image.Width,
            Height = image.Height,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using (FileStream file = new(InputPath(job), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await content.CopyToAsync(file, cancellation).ConfigureAwait(false);
        }

        await _lock.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            await WriteAsync(job, cancellation).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }

        return job;
    }

    /// <summary>The job, or null when there is none with that id.</summary>
    public async Task<ConversionJob?> GetAsync(string? id, CancellationToken cancellation = default)
    {
        if (!IsValidId(id))
        {
            return null;
        }

        string path = Path.Combine(JobDirectory(id!), "job.json");
        if (!File.Exists(path))
        {
            return null;
        }

        // Reads take no lock, so one can meet the moment a write replaces job.json (a sharing violation on Windows):
        // retry briefly rather than fail the caller, which may be a background worker.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                byte[] bytes = await File.ReadAllBytesAsync(path, cancellation).ConfigureAwait(false);   // open only while reading
                return JsonSerializer.Deserialize<ConversionJob>(bytes, Json);
            }
            catch (Exception e) when (attempt < 10 && e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(10 * attempt, cancellation).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Changes the job under the store's lock. <paramref name="change"/> returns false to leave it as it was (for example
    /// when the job is no longer in the state the change expects). Returns the job after the call, or null if it is gone.
    /// </summary>
    public async Task<(ConversionJob? Job, bool Changed)> UpdateAsync(string id, Func<ConversionJob, bool> change, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _lock.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            ConversionJob? job = await GetAsync(id, cancellation).ConfigureAwait(false);
            if (job is null)
            {
                return (null, false);
            }

            if (!change(job))
            {
                return (job, false);
            }

            job.UpdatedAt = _clock.GetUtcNow();
            await WriteAsync(job, cancellation).ConfigureAwait(false);
            return (job, true);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Remembers that Razorpay order <paramref name="orderId"/> pays for job <paramref name="jobId"/>.</summary>
    public Task MapOrderAsync(string orderId, string jobId, CancellationToken cancellation = default) =>
        File.WriteAllTextAsync(OrderPath(orderId), Checked(jobId), cancellation);

    /// <summary>The job paid for by <paramref name="orderId"/>, or null.</summary>
    public async Task<string?> FindJobByOrderAsync(string? orderId, CancellationToken cancellation = default)
    {
        if (orderId is null || !OrderIdPattern().IsMatch(orderId) || !File.Exists(OrderPath(orderId)))
        {
            return null;
        }

        string id = (await File.ReadAllTextAsync(OrderPath(orderId), cancellation).ConfigureAwait(false)).Trim();
        return IsValidId(id) ? id : null;
    }

    /// <summary>Every job id on disk.</summary>
    public IEnumerable<string> AllIds() =>
        Directory.EnumerateDirectories(JobsRoot).Select(Path.GetFileName).Where(IsValidId).Select(n => n!);

    /// <summary>Deletes the job, its files and its order mapping.</summary>
    public async Task DeleteAsync(string id, CancellationToken cancellation = default)
    {
        await _lock.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            ConversionJob? job = await GetAsync(id, cancellation).ConfigureAwait(false);
            if (job?.OrderId is string order && OrderIdPattern().IsMatch(order) && File.Exists(OrderPath(order)))
            {
                File.Delete(OrderPath(order));
            }

            if (Directory.Exists(JobDirectory(id)))
            {
                Directory.Delete(JobDirectory(id), recursive: true);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>A safe display form of an uploaded file's name.</summary>
    public static string DisplayName(string? name)
    {
        string file = Path.GetFileName(name ?? string.Empty);
        string clean = new([.. file.Where(c => !char.IsControl(c)).Take(120)]);
        return clean.Length == 0 ? "mock-up" : clean;
    }

    private async Task WriteAsync(ConversionJob job, CancellationToken cancellation)
    {
        string path = Path.Combine(JobDirectory(job.Id), "job.json");
        string temp = path + ".tmp";
        await using (FileStream file = new(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(file, job, Json, cancellation).ConfigureAwait(false);
        }

        // On Windows the replace fails while a lock-free reader (a status poll) has job.json open: retry briefly.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < 50 && e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(Math.Min(5 * attempt, 50), CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private string OrderPath(string orderId) =>
        OrderIdPattern().IsMatch(orderId) ? Path.Combine(OrdersRoot, orderId) : throw new ArgumentException("Not a Razorpay order id.", nameof(orderId));

    private static string Checked(string id) => IsValidId(id) ? id : throw new ArgumentException("Not a job id.", nameof(id));

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex("^order_[A-Za-z0-9]{1,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex OrderIdPattern();
}
