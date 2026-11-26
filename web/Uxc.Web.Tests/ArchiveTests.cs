using System.Globalization;
using System.Text.Json;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Uxc.Web.Models;
using Uxc.Web.Services;

namespace Uxc.Web.Tests;

/// <summary>An archive store that records every upload and can be told to fail.</summary>
internal sealed class RecordingArchiveStore : IArchiveStore
{
    public List<(string Container, string Path, string ContentType)> Uploads { get; } = [];

    public bool Fail { get; set; }

    public Task UploadFileAsync(string container, string path, string localPath, string contentType, CancellationToken cancellation)
    {
        Assert.True(File.Exists(localPath), localPath);
        return Record(container, path, contentType);
    }

    public Task UploadTextAsync(string container, string path, string text, string contentType, CancellationToken cancellation) =>
        Record(container, path, contentType);

    private Task Record(string container, string path, string contentType)
    {
        if (Fail)
        {
            throw new IOException("storage unavailable");
        }

        Uploads.Add((container, path, contentType));
        return Task.CompletedTask;
    }
}

public sealed class ArchiveServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-web-tests", Guid.NewGuid().ToString("N"));
    private readonly JobStore _store;
    private readonly RecordingArchiveStore _archive = new();
    private readonly ArchiveService _service;

    public ArchiveServiceTests()
    {
        _store = new JobStore(_root, TimeProvider.System);
        DeliveryService delivery = new(_store, new NoEmail(), Options.Create(new EmailOptions()), Options.Create(new PortalOptions()),
            Options.Create(new PricingOptions()), NullLogger<DeliveryService>.Instance);
        _service = new ArchiveService(_store, _archive, delivery, Options.Create(new ArchiveOptions()), NullLogger<ArchiveService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Successful_conversion_goes_to_successful_with_the_real_package()
    {
        ConversionJob job = await ConvertedAsync("Login Screen.png", JobState.AwaitingPayment, new DateTimeOffset(2026, 11, 26, 23, 59, 0, TimeSpan.FromHours(-5)));
        await _service.ArchiveAsync(job.Id, CancellationToken.None);

        string folder = $"2026-11-27/{job.Id}";   // the completion day in UTC
        Assert.All(_archive.Uploads, u => Assert.Equal("successful", u.Container));
        Assert.Equal(
            [$"{folder}/Login-Screen-html.zip", $"{folder}/mockup-Login-Screen.png", $"{folder}/customer.json", $"{folder}/validation-report.json", $"{folder}/summary.json"],
            _archive.Uploads.Select(u => u.Path));
        Assert.Equal("application/zip", _archive.Uploads[0].ContentType);
        Assert.NotNull((await _store.GetAsync(job.Id))!.ArchivedAt);
    }

    [Theory]
    [InlineData(JobState.FidelityNotMet)]
    [InlineData(JobState.Failed)]
    public async Task Failed_conversion_goes_to_failures_with_mockup_and_reasons(JobState state)
    {
        ConversionJob job = await ConvertedAsync("dash.jpg", state, new DateTimeOffset(2026, 3, 5, 10, 0, 0, TimeSpan.Zero));
        await _service.ArchiveAsync(job.Id, CancellationToken.None);

        string folder = $"2026-03-05/{job.Id}";
        Assert.All(_archive.Uploads, u => Assert.Equal("failures", u.Container));
        List<string> paths = [.. _archive.Uploads.Select(u => u.Path)];
        Assert.Contains($"{folder}/mockup-dash.jpg", paths);
        Assert.Contains($"{folder}/customer.json", paths);
        Assert.Contains($"{folder}/reasons.txt", paths);
        Assert.Contains($"{folder}/uxc-result.json", paths);
        Assert.Contains($"{folder}/uxc-stderr.txt", paths);
        Assert.Contains($"{folder}/render.png", paths);
        Assert.Equal($"{folder}/reasons.json", paths[^1]);   // the completeness marker comes last
        Assert.DoesNotContain(paths, p => p.EndsWith(".zip", StringComparison.Ordinal));   // no package for an unsold conversion
    }

    [Fact]
    public async Task A_failed_upload_leaves_the_job_unarchived_for_a_retry()
    {
        ConversionJob job = await ConvertedAsync("a.png", JobState.FidelityNotMet, DateTimeOffset.UtcNow);
        _archive.Fail = true;
        await Assert.ThrowsAsync<IOException>(() => _service.ArchiveAsync(job.Id, CancellationToken.None));
        Assert.Null((await _store.GetAsync(job.Id))!.ArchivedAt);

        _archive.Fail = false;
        await _service.ArchiveAsync(job.Id, CancellationToken.None);
        int uploads = _archive.Uploads.Count;
        await _service.ArchiveAsync(job.Id, CancellationToken.None);   // archived once only
        Assert.Equal(uploads, _archive.Uploads.Count);
    }

    [Fact]
    public async Task Jobs_still_converting_are_not_archived()
    {
        ConversionJob job = await ConvertedAsync("a.png", JobState.Converting, DateTimeOffset.UtcNow);
        await _service.ArchiveAsync(job.Id, CancellationToken.None);
        Assert.Empty(_archive.Uploads);
    }

    [Fact]
    public async Task Retention_keeps_an_expired_job_until_it_is_archived()
    {
        ConversionJob job = await ConvertedAsync("a.png", JobState.FidelityNotMet, DateTimeOffset.UtcNow.AddDays(-30));
        string json = Path.Combine(_store.JobDirectory(job.Id), "job.json");
        string text = (await File.ReadAllTextAsync(json)).Replace(job.UpdatedAt.ToString("O", CultureInfo.InvariantCulture), DateTimeOffset.UtcNow.AddDays(-30).ToString("O", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        await File.WriteAllTextAsync(json, text);
        RetentionWorker retention = new(_store, Options.Create(new StorageOptions { RetentionDays = 7 }), Options.Create(new ArchiveOptions()), TimeProvider.System, NullLogger<RetentionWorker>.Instance);

        await retention.SweepAsync(CancellationToken.None);
        Assert.NotNull(await _store.GetAsync(job.Id));

        await _store.UpdateAsync(job.Id, j => { j.ArchivedAt = DateTimeOffset.UtcNow; return true; });
        text = (await File.ReadAllTextAsync(json));
        using (JsonDocument doc = JsonDocument.Parse(text))
        {
            text = text.Replace(doc.RootElement.GetProperty("UpdatedAt").GetString()!, DateTimeOffset.UtcNow.AddDays(-30).ToString("O", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        await File.WriteAllTextAsync(json, text);
        await retention.SweepAsync(CancellationToken.None);
        Assert.Null(await _store.GetAsync(job.Id));
    }

    [Theory]
    [InlineData("failures", true)]
    [InlineData("successful", true)]
    [InlineData("Failures", false)]
    [InlineData("ab", false)]
    [InlineData("a--b", false)]
    [InlineData("-abc", false)]
    public void Container_names_follow_azure_rules(string name, bool valid) => Assert.Equal(valid, PortalSetup.ValidContainer(name));

    private static readonly CustomerDetails Customer = new()
    {
        Name = "Grace Hopper", Email = "someone@example.com", Company = "Navy Labs", AddressLine1 = "2 Harbour Road",
        City = "Arlington", State = "VA", PostalCode = "22201", Country = "United States",
    };

    private async Task<ConversionJob> ConvertedAsync(string name, JobState state, DateTimeOffset completed)
    {
        byte[] bytes = name.EndsWith(".png", StringComparison.Ordinal) ? Images.Png(100, 80) : Images.Jpeg(100, 80);
        ConversionJob job;
        using (MemoryStream content = new(bytes))
        {
            job = await _store.CreateAsync(Customer, name, new ImageCheck(name.EndsWith(".png", StringComparison.Ordinal) ? ".png" : ".jpg", 100, 80), content, CancellationToken.None);
        }

        double similarity = state == JobState.AwaitingPayment ? 0.995 : 0.95;
        if (state != JobState.Converting)
        {
            ConversionOutcome outcome = FakeOutput.Write(_store.OutputDirectory(job.Id), similarity);
            await File.WriteAllTextAsync(Path.Combine(_store.JobDirectory(job.Id), "uxc-stdout.json"), outcome.Stdout);
            await File.WriteAllTextAsync(Path.Combine(_store.JobDirectory(job.Id), "uxc-stderr.txt"), "uxc: warning: example");
        }

        (ConversionJob? updated, _) = await _store.UpdateAsync(job.Id, j =>
        {
            j.State = state;
            j.VisualSimilarity = similarity;
            j.Threshold = 0.99;
            j.CompletedAt = completed;
            j.Reasons = state == JobState.AwaitingPayment ? [] : [new FidelityReason("Measured fidelity is 95.00%", "below the guarantee")];
            return true;
        });
        return updated!;
    }

    private sealed class NoEmail : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellation) => Task.CompletedTask;
    }
}

/// <summary>
/// The real Azure Blob Storage client against the Azurite emulator. Opt-in: start Azurite
/// (<c>npx azurite-blob --inMemoryPersistence</c>) and set <c>UXC_AZURITE=1</c>.
/// </summary>
public sealed class AzureBlobArchiveStoreTests
{
    private const string Azurite = "UseDevelopmentStorage=true";

    [Fact]
    public async Task Uploads_to_date_folders_in_auto_created_containers()
    {
        if (Environment.GetEnvironmentVariable("UXC_AZURITE") != "1")
        {
            return;   // emulator not requested
        }

        string container = "t" + Guid.NewGuid().ToString("N")[..12];
        AzureBlobArchiveStore store = new(Options.Create(new ArchiveOptions { ConnectionString = Azurite }));
        string file = Path.GetTempFileName();
        await File.WriteAllBytesAsync(file, Images.Png(4, 4));
        try
        {
            await store.UploadFileAsync(container, "2026-11-26/job1/mockup-a.png", file, "image/png", CancellationToken.None);
            await store.UploadTextAsync(container, "2026-11-26/job1/reasons.json", "{\"a\":1}", "application/json", CancellationToken.None);
            await store.UploadTextAsync(container, "2026-11-26/job1/reasons.json", "{\"a\":2}", "application/json", CancellationToken.None);   // retry overwrites

            BlobContainerClient client = new BlobServiceClient(Azurite).GetBlobContainerClient(container);
            List<string> names = [];
            await foreach (BlobItem item in client.GetBlobsAsync())
            {
                names.Add(item.Name);
            }

            Assert.Equal(["2026-11-26/job1/mockup-a.png", "2026-11-26/job1/reasons.json"], names);
            BlobProperties props = (await client.GetBlobClient("2026-11-26/job1/mockup-a.png").GetPropertiesAsync()).Value;
            Assert.Equal("image/png", props.ContentType);
            string json = (await client.GetBlobClient("2026-11-26/job1/reasons.json").DownloadContentAsync()).Value.Content.ToString();
            Assert.Equal("{\"a\":2}", json);
            await client.DeleteAsync();
        }
        finally
        {
            File.Delete(file);
        }
    }
}
