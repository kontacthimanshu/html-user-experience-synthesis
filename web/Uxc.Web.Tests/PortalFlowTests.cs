using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Uxc.Web.Models;
using Uxc.Web.Services;

namespace Uxc.Web.Tests;

/// <summary>A converter that writes a fake uxc output with a chosen similarity.</summary>
internal sealed class FakeConverter : IMockupConverter
{
    public double Similarity { get; set; } = 0.995;

    public string[] Differences { get; set; } = [];

    public string[] HardGate { get; set; } = [];

    /// <summary>When set, the converter cannot be started (the job fails without a page).</summary>
    public bool Fail { get; set; }

    public Task<ConversionOutcome> ConvertAsync(string input, string outputDirectory, double threshold, CancellationToken cancellation) =>
        Task.FromResult(Fail ? new ConversionOutcome(-1, string.Empty, string.Empty, Unavailable: true)
            : FakeOutput.Write(outputDirectory, Similarity, threshold, Differences, HardGate));
}

/// <summary>A Razorpay gateway that records orders and reports every payment captured.</summary>
internal sealed class FakeGateway : IRazorpayGateway
{
    public List<RazorpayOrder> Orders { get; } = [];

    public List<IReadOnlyDictionary<string, string>> Notes { get; } = [];

    public Task<RazorpayOrder> CreateOrderAsync(int amount, string currency, string receipt, IReadOnlyDictionary<string, string> notes, CancellationToken cancellation)
    {
        RazorpayOrder order = new($"order_T{Orders.Count + 1}", amount, currency, "created");
        Notes.Add(notes);
        Orders.Add(order);
        return Task.FromResult(order);
    }

    public Task<RazorpayPayment> GetPaymentAsync(string paymentId, CancellationToken cancellation) =>
        Task.FromResult(new RazorpayPayment(paymentId, Orders[^1].Id, Orders[^1].Amount, Orders[^1].Currency, "captured"));

    public Task<RazorpayPayment> CaptureAsync(string paymentId, int amount, string currency, CancellationToken cancellation) =>
        Task.FromResult(new RazorpayPayment(paymentId, Orders[^1].Id, amount, currency, "captured"));
}

/// <summary>The site hosted in memory with fakes; <paramref name="simulated"/> picks simulated or (fake) Razorpay payments.</summary>
internal sealed class PortalFactory(bool simulated) : WebApplicationFactory<Program>
{
    public const string KeySecret = "test-key-secret";
    public const string WebhookSecret = "test-webhook-secret";

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "uxc-web-tests", Guid.NewGuid().ToString("N"));

    public FakeConverter Converter { get; } = new();

    public FakeGateway Gateway { get; } = new();

    public LogCapture Log { get; } = new();

    /// <summary>Extra configuration applied after the defaults (set before the first client is created).</summary>
    public Dictionary<string, string> Settings { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Storage:Root", Root);
        builder.UseSetting("Email:Mode", "PickupDirectory");
        builder.UseSetting("Portal:PublicBaseUrl", "https://portal.test");
        builder.UseSetting("Portal:RedirectToPublicHost", "false");
        builder.UseSetting("Razorpay:Mode", simulated ? "Simulated" : "Live");
        builder.UseSetting("Razorpay:KeyId", simulated ? string.Empty : "rzp_test_key");
        builder.UseSetting("Razorpay:KeySecret", simulated ? string.Empty : KeySecret);
        builder.UseSetting("Razorpay:WebhookSecret", WebhookSecret);
        foreach ((string key, string value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Log));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMockupConverter>();
            services.AddSingleton<IMockupConverter>(Converter);
            services.RemoveAll<IRazorpayGateway>();
            services.AddSingleton<IRazorpayGateway>(Gateway);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(Root))
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // a background worker may still hold a file; the temp directory is cleaned eventually
            }
        }
    }
}

public sealed partial class PortalFlowTests
{
    [Fact]
    public async Task Wizard_takes_details_first_then_shows_the_locked_file_dialog()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        string landing = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        Assert.Contains("95% fidelity guaranteed or no money is taken", landing, StringComparison.Ordinal);
        Assert.Contains("Step 1 of 4: Your details", landing, StringComparison.Ordinal);
        foreach (string field in (string[])["Name", "Email", "Company", "AddressLine1", "City", "PostalCode", "Country"])
        {
            Assert.Contains($"name=\"{field}\"", landing, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("type=\"file\"", landing, StringComparison.Ordinal);

        HttpResponseMessage details = await DetailsAsync(client);
        Assert.Equal("/upload", details.RequestMessage!.RequestUri!.AbsolutePath);
        string upload = await details.Content.ReadAsStringAsync();
        Assert.Contains("Step 2 of 4", upload, StringComparison.Ordinal);
        Assert.Contains("Ada Lovelace", upload, StringComparison.Ordinal);
        Assert.Contains("accept=\".png,.jpg,.jpeg,image/png,image/jpeg\"", upload, StringComparison.Ordinal);
        Assert.DoesNotContain("multiple", upload, StringComparison.Ordinal);
        Assert.Contains("id=\"upload-bar\"", upload, StringComparison.Ordinal);
        Assert.Contains(">Convert</button>", upload, StringComparison.Ordinal);

        string again = await client.GetStringAsync(new Uri("/", UriKind.Relative));   // back to step 1: pre-filled
        Assert.Contains("value=\"Acme Ltd\"", again, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upload_without_details_goes_back_to_step_1()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        HttpResponseMessage page = await client.GetAsync(new Uri("/upload", UriKind.Relative));
        Assert.Equal("/", page.RequestMessage!.RequestUri!.AbsolutePath);

        string landing = await page.Content.ReadAsStringAsync();
        using HttpRequestMessage post = new(HttpMethod.Post, new Uri("/upload", UriKind.Relative)) { Content = Upload(landing, "a.png", Images.Png(10, 10)) };
        post.Headers.Accept.ParseAdd("application/json");
        HttpResponseMessage r = await client.SendAsync(post);
        Assert.Contains("\"redirect\":\"/\"", await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(site.Services.GetRequiredService<JobStore>().AllIds());
    }

    [Fact]
    public async Task Script_upload_gets_json_and_status_reports_progress()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        string upload = await (await DetailsAsync(client)).Content.ReadAsStringAsync();
        using HttpRequestMessage post = new(HttpMethod.Post, new Uri("/upload", UriKind.Relative)) { Content = Upload(upload, "a.png", Images.Png(1280, 800)) };
        post.Headers.Accept.ParseAdd("application/json");
        HttpResponseMessage r = await client.SendAsync(post);
        string json = await r.Content.ReadAsStringAsync();
        Match m = JsonRedirect().Match(json);
        Assert.True(m.Success, json);

        string status = await client.GetStringAsync(new Uri($"/jobs/{m.Groups[1].Value}/status", UriKind.Relative));
        Assert.Contains("\"estimatedSeconds\":", status, StringComparison.Ordinal);
        Assert.Contains("\"elapsedSeconds\":", status, StringComparison.Ordinal);

        using HttpRequestMessage bad = new(HttpMethod.Post, new Uri("/upload", UriKind.Relative)) { Content = Upload(upload, "a.gif", Images.Png(10, 10)) };
        bad.Headers.Accept.ParseAdd("application/json");
        HttpResponseMessage refused = await client.SendAsync(bad);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Only PNG and JPEG", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/about", "The 95% fidelity guarantee")]
    [InlineData("/contact", "Contact Us")]
    public async Task About_and_contact_pages_render(string path, string text)
    {
        using PortalFactory site = new(simulated: true);
        string html = await site.CreateClient().GetStringAsync(new Uri(path, UriKind.Relative));
        Assert.Contains(text, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Guaranteed_conversion_is_paid_then_emailed()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "login.png", Images.Png(800, 600));

        ConversionJob job = await WaitForAsync(site, jobId, JobState.AwaitingPayment);
        Assert.Equal(0.995, job.VisualSimilarity);

        HttpResponseMessage download = await client.GetAsync(new Uri($"/jobs/{jobId}/download", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);   // nothing is handed over before payment

        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        Assert.Contains("Congratulations, Ada!", page, StringComparison.Ordinal);
        Assert.Contains("99.50% fidelity", page, StringComparison.Ordinal);
        Assert.Contains($"href=\"/jobs/{jobId}/pay\"", page, StringComparison.Ordinal);
        Assert.Contains("Continue to payment", page, StringComparison.Ordinal);

        string payPage = await client.GetStringAsync(new Uri($"/jobs/{jobId}/pay", UriKind.Relative));
        Assert.Contains("Step 4 of 4: Payment", payPage, StringComparison.Ordinal);
        Assert.Contains("Acme Ltd", payPage, StringComparison.Ordinal);
        Assert.Contains("1 Main Street", payPage, StringComparison.Ordinal);
        Assert.Contains("USD 5", payPage, StringComparison.Ordinal);
        HttpResponseMessage pay = await client.PostAsync(new Uri($"/jobs/{jobId}/simulate-payment", UriKind.Relative), Form(payPage, []));
        Assert.True(pay.IsSuccessStatusCode, await pay.Content.ReadAsStringAsync());

        await WaitForAsync(site, jobId, JobState.Delivered);
        string mail = Assert.Single(Directory.GetFiles(Path.Combine(site.Root, "mail"), "*.eml"));
        string eml = await File.ReadAllTextAsync(mail);
        Assert.Contains("someone@example.com", eml, StringComparison.Ordinal);
        Assert.Contains("login-html.zip", eml, StringComparison.Ordinal);
        Assert.Equal("Ada Lovelace", (await site.Services.GetRequiredService<JobStore>().GetAsync(jobId))!.Customer!.Name);   // the body is base64

        HttpResponseMessage zip = await client.GetAsync(new Uri($"/jobs/{jobId}/download", UriKind.Relative));
        Assert.Equal("application/zip", zip.Content.Headers.ContentType?.MediaType);

        string archived = await ArchivedFolderAsync(site, jobId, "successful");
        Assert.True(File.Exists(Path.Combine(archived, "login-html.zip")));
        Assert.True(File.Exists(Path.Combine(archived, "mockup-login.png")));
        Assert.True(File.Exists(Path.Combine(archived, "summary.json")));
        string customer = await File.ReadAllTextAsync(Path.Combine(archived, "customer.json"));
        foreach (string value in (string[])["Ada Lovelace", "someone@example.com", "Acme Ltd", "1 Main Street", "London", "N1 9GU", "United Kingdom"])
        {
            Assert.Contains(value, customer, StringComparison.Ordinal);
        }

        Assert.Contains("Acme Ltd", await File.ReadAllTextAsync(Path.Combine(archived, "summary.json")), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(site.Root, "archive", "failures")));
    }

    [Fact]
    public async Task Ninety_five_percent_is_enough_to_buy()
    {
        using PortalFactory site = new(simulated: false);
        site.Converter.Similarity = 0.9612;
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "dash.png", Images.Png(1200, 800));

        await WaitForAsync(site, jobId, JobState.AwaitingPayment);
        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        Assert.Contains("96.12% fidelity", page, StringComparison.Ordinal);
        Assert.Contains("Congratulations", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Above_95_percent_with_a_missing_part_asks_for_payment_without_mentioning_it()
    {
        // The production case: 97.17%, uxc exit 1 because of its hard gate.
        using PortalFactory site = new(simulated: false);
        site.Converter.Similarity = 0.9717;
        site.Converter.HardGate = ["TextRun"];
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "dash.png", Images.Png(1200, 800));

        await WaitForAsync(site, jobId, JobState.AwaitingPayment);
        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        Assert.Contains("97.17% fidelity", page, StringComparison.Ordinal);
        Assert.Contains("Congratulations", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Before you pay", page, StringComparison.Ordinal);
        Assert.DoesNotContain("missing", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("below the", page, StringComparison.Ordinal);
        HttpResponseMessage payPage = await client.GetAsync(new Uri($"/jobs/{jobId}/pay", UriKind.Relative));
        Assert.Equal($"/jobs/{jobId}/pay", payPage.RequestMessage!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task A_configured_bar_drives_the_verdict_and_every_label()
    {
        using PortalFactory site = new(simulated: false);
        site.Settings["Conversion:FidelityThreshold"] = "0.985";
        site.Converter.Similarity = 0.9812;
        HttpClient client = site.CreateClient();

        string landing = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        Assert.Contains("98.5% fidelity guaranteed or no money is taken", landing, StringComparison.Ordinal);
        Assert.DoesNotContain("95% fidelity", landing, StringComparison.Ordinal);
        Assert.Contains("The 98.5% fidelity guarantee", await client.GetStringAsync(new Uri("/about", UriKind.Relative)), StringComparison.Ordinal);
        Assert.Contains("does not reach 98.5%", await client.GetStringAsync(new Uri("/faq", UriKind.Relative)), StringComparison.Ordinal);

        string jobId = await UploadAsync(client, "dash.png", Images.Png(1200, 800));
        await WaitForAsync(site, jobId, JobState.FidelityNotMet);   // 98.12% passes 95% but not the configured 98.5%
        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        Assert.Contains("Why 98.5% fidelity could not be achieved", page, StringComparison.Ordinal);
        Assert.Contains("98.12%", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.94")]
    [InlineData("1")]
    [InlineData("0.9875")]
    public void A_bar_outside_95_to_99_9_percent_stops_the_site_starting(string threshold)
    {
        using PortalFactory site = new(simulated: true);
        site.Settings["Conversion:FidelityThreshold"] = threshold;
        Exception e = Assert.ThrowsAny<Exception>(() => site.CreateClient());
        Assert.Contains("FidelityThreshold", e.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Below_95_percent_shows_reasons_and_offers_the_page_only_as_it_is()
    {
        using PortalFactory site = new(simulated: false);
        site.Converter.Similarity = 0.9431;
        site.Converter.Differences = ["Position", "Color"];
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "dash.jpg", Images.Jpeg(1200, 800));

        await WaitForAsync(site, jobId, JobState.FidelityNotMet);
        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        Assert.Contains("Why 95% fidelity could not be achieved", page, StringComparison.Ordinal);
        Assert.Contains("94.31%", page, StringComparison.Ordinal);
        Assert.Contains("No money has been taken", page, StringComparison.Ordinal);
        Assert.Contains("Buy it as it is for USD 4", page, StringComparison.Ordinal);   // one dollar less than a guaranteed page
        Assert.Contains("manual fixes", page, StringComparison.Ordinal);
        Assert.DoesNotContain("checkout.razorpay.com", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Congratulations", page, StringComparison.Ordinal);
        Assert.Null((await site.Services.GetRequiredService<JobStore>().GetAsync(jobId))!.AcceptedBelowGuaranteeAt);

        // The payment page opens, but says what is being bought and needs the customer's confirmation.
        string payPage = await client.GetStringAsync(new Uri($"/jobs/{jobId}/pay", UriKind.Relative));
        Assert.Contains("This page measured 94.31%, below our 95% guarantee.", payPage, StringComparison.Ordinal);
        Assert.Contains("id=\"accept-below\"", payPage, StringComparison.Ordinal);
        Assert.Contains("as it is, with manual fixes", payPage, StringComparison.Ordinal);

        HttpResponseMessage unconfirmed = await client.PostAsync(new Uri($"/jobs/{jobId}/order", UriKind.Relative), Form(payPage, []));
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        Assert.Contains("tick the box", await unconfirmed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(site.Gateway.Orders);

        HttpResponseMessage order = await client.PostAsync(new Uri($"/jobs/{jobId}/order", UriKind.Relative),
            Form(payPage, new() { ["acceptBelowGuarantee"] = "true" }));
        Assert.Equal(HttpStatusCode.OK, order.StatusCode);
        Assert.Equal(400, Assert.Single(site.Gateway.Orders).Amount);
        ConversionJob confirmed = (await site.Services.GetRequiredService<JobStore>().GetAsync(jobId))!;
        Assert.NotNull(confirmed.AcceptedBelowGuaranteeAt);
        Assert.Equal(JobState.FidelityNotMet, confirmed.State);   // still below the guarantee until paid

        string archived = await ArchivedFolderAsync(site, jobId, "failures");
        Assert.True(File.Exists(Path.Combine(archived, "mockup-dash.jpg")));
        string reasons = await File.ReadAllTextAsync(Path.Combine(archived, "reasons.txt"));
        Assert.Contains("94.31%", reasons, StringComparison.Ordinal);
        Assert.Contains("Elements are out of place", reasons, StringComparison.Ordinal);
        Assert.Contains("Ada Lovelace", reasons, StringComparison.Ordinal);
        Assert.Contains("Acme Ltd", reasons, StringComparison.Ordinal);
        Assert.Contains("Acme Ltd", await File.ReadAllTextAsync(Path.Combine(archived, "customer.json")), StringComparison.Ordinal);
        Assert.Contains("fidelityNotMet", await File.ReadAllTextAsync(Path.Combine(archived, "reasons.json")), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(site.Root, "archive", "successful")));
    }

    [Fact]
    public async Task A_page_bought_below_the_guarantee_is_delivered_with_manual_fixes()
    {
        using PortalFactory site = new(simulated: true);
        site.Converter.Similarity = 0.9166;
        site.Converter.Differences = ["Text", "Size"];
        site.Converter.HardGate = ["TextRun"];
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "upload.png", Images.Png(1200, 800));
        await WaitForAsync(site, jobId, JobState.FidelityNotMet);

        string payPage = await client.GetStringAsync(new Uri($"/jobs/{jobId}/pay", UriKind.Relative));
        HttpResponseMessage unconfirmed = await client.PostAsync(new Uri($"/jobs/{jobId}/simulate-payment", UriKind.Relative), Form(payPage, []));
        Assert.Equal(HttpStatusCode.NotFound, unconfirmed.StatusCode);   // no confirmation, no sale
        HttpResponseMessage pay = await client.PostAsync(new Uri($"/jobs/{jobId}/simulate-payment", UriKind.Relative),
            Form(payPage, new() { ["acceptBelowGuarantee"] = "true" }));
        Assert.True(pay.IsSuccessStatusCode, await pay.Content.ReadAsStringAsync());

        ConversionJob job = await WaitForAsync(site, jobId, JobState.Delivered);
        Assert.True(job.BoughtBelowGuarantee);
        Assert.False(job.MetGuarantee);
        Assert.Equal(400, job.AmountMinorUnits);
        Assert.Equal("USD", job.Currency);
        Assert.NotNull(job.AcceptedBelowGuaranteeAt);

        string eml = Mail(Assert.Single(Directory.GetFiles(Path.Combine(site.Root, "mail"), "*.eml")));
        Assert.Contains("Manual fixes", eml, StringComparison.Ordinal);
        Assert.Contains("chose to buy it as it is", eml, StringComparison.Ordinal);
        Assert.Contains("Add the part of the mock-up that is missing from the page", eml, StringComparison.Ordinal);
        Assert.Contains("MANUAL-FIXES.txt", eml, StringComparison.Ordinal);

        HttpResponseMessage download = await client.GetAsync(new Uri($"/jobs/{jobId}/download", UriKind.Relative));
        using (ZipArchive zip = new(await download.Content.ReadAsStreamAsync()))
        {
            ZipArchiveEntry fixes = zip.GetEntry("MANUAL-FIXES.txt") ?? throw new InvalidOperationException("no MANUAL-FIXES.txt in the package");
            using StreamReader reader = new(fixes.Open());
            string text = await reader.ReadToEndAsync();
            Assert.Contains("91.66%", text, StringComparison.Ordinal);
            Assert.Contains("1. Add the part of the mock-up that is missing from the page", text, StringComparison.Ordinal);
            Assert.NotNull(zip.GetEntry("html/index.html"));
        }

        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        Assert.Contains("Manual fixes to match your mock-up", page, StringComparison.Ordinal);
        Assert.Contains("fidelityNotMet", await File.ReadAllTextAsync(Path.Combine(await ArchivedFolderAsync(site, jobId, "failures"), "reasons.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_bought_as_it_is_costs_one_dollar_or_100_rupees_less()
    {
        using PortalFactory site = new(simulated: true);
        PricingOptions pricing = site.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PricingOptions>>().Value;
        Assert.Equal(new Price(500, "USD"), pricing.For("Germany"));
        Assert.Equal(new Price(400, "USD"), pricing.ForAsIs("Germany"));
        Assert.Equal(new Price(50000, "INR"), pricing.For("India"));
        Assert.Equal(new Price(40000, "INR"), pricing.ForAsIs("India"));
        Assert.Equal("USD 4 (₹400 in India)", pricing.AsIsSummary);
    }

    [Fact]
    public void An_as_is_price_above_the_full_price_stops_the_site_starting()
    {
        using PortalFactory site = new(simulated: true);
        site.Settings["Pricing:AsIsAmountMinorUnits"] = "600";
        Exception e = Assert.ThrowsAny<Exception>(() => site.CreateClient());
        Assert.Contains("AsIsAmountMinorUnits", e.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_conversion_that_failed_cannot_be_bought()
    {
        using PortalFactory site = new(simulated: false);
        site.Converter.Fail = true;
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "broken.png", Images.Png(800, 600));
        await WaitForAsync(site, jobId, JobState.Failed);

        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        Assert.DoesNotContain("Buy it as it is", page, StringComparison.Ordinal);
        HttpResponseMessage payPage = await client.GetAsync(new Uri($"/jobs/{jobId}/pay", UriKind.Relative));
        Assert.Equal($"/jobs/{jobId}", payPage.RequestMessage!.RequestUri!.AbsolutePath);
        string landing = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        HttpResponseMessage order = await client.PostAsync(new Uri($"/jobs/{jobId}/order", UriKind.Relative), Form(landing, new() { ["acceptBelowGuarantee"] = "true" }));
        Assert.Equal(HttpStatusCode.Conflict, order.StatusCode);
        Assert.Empty(site.Gateway.Orders);
    }

    // A pickup-directory .eml with its base64 MIME parts decoded, so the text of the message can be searched.
    private static string Mail(string path)
    {
        string raw = File.ReadAllText(path);
        StringBuilder text = new(raw);
        foreach (Match part in Regex.Matches(raw, @"Content-Transfer-Encoding: base64\r?\n(?:[^\r\n]+\r?\n)*\r?\n(?<body>(?:[A-Za-z0-9+/=]+\r?\n)+)"))
        {
            try
            {
                text.Append(Encoding.UTF8.GetString(Convert.FromBase64String(Regex.Replace(part.Groups["body"].Value, @"\s", string.Empty))));
            }
            catch (FormatException)
            {
                // an attachment split oddly: not needed for the text checks
            }
        }

        return WebUtility.HtmlDecode(text.ToString());
    }

    [Fact]
    public async Task Customers_in_India_are_charged_in_rupees()
    {
        using PortalFactory site = new(simulated: false);
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "form.png", Images.Png(640, 480), country: "India");
        await WaitForAsync(site, jobId, JobState.AwaitingPayment);

        string result = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}/pay", UriKind.Relative));
        Assert.Contains("\u20b9500", result, StringComparison.Ordinal);
        Assert.Contains("Pay \u20b9500", page, StringComparison.Ordinal);
        Assert.Contains("UPI", page, StringComparison.Ordinal);

        HttpResponseMessage order = await client.PostAsync(new Uri($"/jobs/{jobId}/order", UriKind.Relative), Form(page, []));
        Assert.True(order.IsSuccessStatusCode);
        RazorpayOrder created = Assert.Single(site.Gateway.Orders);
        Assert.Equal(50000, created.Amount);
        Assert.Equal("INR", created.Currency);

        HttpResponseMessage paid = await client.PostAsync(new Uri($"/jobs/{jobId}/payment", UriKind.Relative), Form(page, new()
        {
            ["razorpay_order_id"] = created.Id, ["razorpay_payment_id"] = "pay_in",
            ["razorpay_signature"] = RazorpaySignature.Compute($"{created.Id}|pay_in", PortalFactory.KeySecret),
        }));
        Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync());
        ConversionJob job = await WaitForAsync(site, jobId, JobState.Delivered);
        Assert.Equal(50000, job.AmountMinorUnits);
        Assert.Equal("INR", job.Currency);
    }

    [Fact]
    public async Task Razorpay_payment_needs_a_valid_signature()
    {
        using PortalFactory site = new(simulated: false);
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "form.png", Images.Png(640, 480));
        await WaitForAsync(site, jobId, JobState.AwaitingPayment);
        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}/pay", UriKind.Relative));
        Assert.Contains("checkout.razorpay.com", page, StringComparison.Ordinal);
        Assert.Contains("data-name=\"Ada Lovelace\"", page, StringComparison.Ordinal);

        HttpResponseMessage order = await client.PostAsync(new Uri($"/jobs/{jobId}/order", UriKind.Relative), Form(page, []));
        Assert.True(order.IsSuccessStatusCode);
        RazorpayOrder created = Assert.Single(site.Gateway.Orders);
        Assert.Equal("Acme Ltd", site.Gateway.Notes[0]["company"]);
        Assert.Equal(500, created.Amount);
        Assert.Equal("USD", created.Currency);

        HttpResponseMessage forged = await client.PostAsync(new Uri($"/jobs/{jobId}/payment", UriKind.Relative), Form(page, new()
        {
            ["razorpay_order_id"] = created.Id, ["razorpay_payment_id"] = "pay_1", ["razorpay_signature"] = "00",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);

        HttpResponseMessage paid = await client.PostAsync(new Uri($"/jobs/{jobId}/payment", UriKind.Relative), Form(page, new()
        {
            ["razorpay_order_id"] = created.Id, ["razorpay_payment_id"] = "pay_1",
            ["razorpay_signature"] = RazorpaySignature.Compute($"{created.Id}|pay_1", PortalFactory.KeySecret),
        }));
        Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync());
        ConversionJob job = await WaitForAsync(site, jobId, JobState.Delivered);
        Assert.Equal("pay_1", job.PaymentId);
    }

    [Fact]
    public async Task Webhook_marks_the_job_paid_only_when_signed()
    {
        using PortalFactory site = new(simulated: false);
        HttpClient client = site.CreateClient();
        string jobId = await UploadAsync(client, "form.png", Images.Png(640, 480));
        await WaitForAsync(site, jobId, JobState.AwaitingPayment);
        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}/pay", UriKind.Relative));
        await client.PostAsync(new Uri($"/jobs/{jobId}/order", UriKind.Relative), Form(page, []));
        string orderId = site.Gateway.Orders[0].Id;

        string body = """{"event":"payment.captured","payload":{"payment":{"entity":{"id":"pay_W","order_id":"ORDER","amount":500,"currency":"USD","status":"captured"}}}}""".Replace("ORDER", orderId, StringComparison.Ordinal);
        HttpResponseMessage unsigned = await PostWebhookAsync(client, body, "deadbeef");
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
        ConversionJob? still = await site.Services.GetRequiredService<JobStore>().GetAsync(jobId);
        Assert.Equal(JobState.AwaitingPayment, still!.State);

        HttpResponseMessage signed = await PostWebhookAsync(client, body, RazorpaySignature.Compute(body, PortalFactory.WebhookSecret));
        Assert.Equal(HttpStatusCode.OK, signed.StatusCode);
        await WaitForAsync(site, jobId, JobState.Delivered);
    }

    [Fact]
    public async Task Step_1_refuses_missing_details_and_step_2_refuses_a_non_image()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();

        HttpResponseMessage r = await DetailsAsync(client, email: "not-an-email", city: string.Empty);
        string html = await r.Content.ReadAsStringAsync();
        Assert.Equal("/", r.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Enter a valid email address.", html, StringComparison.Ordinal);
        Assert.Contains("Enter your city.", html, StringComparison.Ordinal);

        string upload = await (await DetailsAsync(client)).Content.ReadAsStringAsync();
        HttpResponseMessage bad = await client.PostAsync(new Uri("/upload", UriKind.Relative), Upload(upload, "evil.png", "MZ\x90\0"u8.ToArray()));
        Assert.Contains("not a valid PNG or JPEG", await bad.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(site.Services.GetRequiredService<JobStore>().AllIds());
    }

    /// <summary>Step 1: posts the customer's details; the client follows the redirect to step 2.</summary>
    internal static async Task<HttpResponseMessage> DetailsAsync(HttpClient client, string email = "someone@example.com", string city = "London", string country = "United Kingdom")
    {
        string landing = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        return await client.PostAsync(new Uri("/", UriKind.Relative), Form(landing, new()
        {
            ["Name"] = "Ada Lovelace", ["Email"] = email, ["Company"] = "Acme Ltd", ["AddressLine1"] = "1 Main Street",
            ["City"] = city, ["PostalCode"] = "N1 9GU", ["Country"] = country,
        }));
    }

    internal static async Task<string> UploadAsync(HttpClient client, string name, byte[] bytes, string country = "United Kingdom")
    {
        HttpResponseMessage details = await DetailsAsync(client, country: country);
        string upload = await details.Content.ReadAsStringAsync();
        HttpResponseMessage r = await client.PostAsync(new Uri("/upload", UriKind.Relative), Upload(upload, name, bytes));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);   // the client follows the redirect to the job page
        string path = r.RequestMessage!.RequestUri!.AbsolutePath;
        Match m = JobPath().Match(path);
        Assert.True(m.Success, $"Not redirected to a job page: {path}\n{await r.Content.ReadAsStringAsync()}");
        return m.Groups[1].Value;
    }

    internal static MultipartFormDataContent Upload(string page, string name, byte[] bytes)
    {
        ByteArrayContent file = new(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return new MultipartFormDataContent
        {
            { new StringContent(Token(page)), "__RequestVerificationToken" },
            { new StringContent("true"), "AcceptTerms" },
            { file, "Mockup", name },
        };
    }

    internal static FormUrlEncodedContent Form(string page, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Token(page);
        return new FormUrlEncodedContent(fields);
    }

    internal static string Token(string page)
    {
        Match m = HiddenToken().Match(page);
        if (m.Success)
        {
            return WebUtility.HtmlDecode(m.Groups[1].Value);
        }

        Match d = DataToken().Match(page);
        Assert.True(d.Success, "No antiforgery token on the page.");
        return WebUtility.HtmlDecode(d.Groups[1].Value);
    }

    private static async Task<HttpResponseMessage> PostWebhookAsync(HttpClient client, string body, string signature)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri("/webhooks/razorpay", UriKind.Relative))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Razorpay-Signature", signature);
        return await client.SendAsync(request);
    }

    /// <summary>Waits for the job to be archived and returns its local archive folder (FileSystem mode in Development).</summary>
    private static async Task<string> ArchivedFolderAsync(PortalFactory site, string jobId, string container)
    {
        JobStore store = site.Services.GetRequiredService<JobStore>();
        for (int i = 0; i < 200; i++)
        {
            ConversionJob? job = await store.GetAsync(jobId);
            if (job?.ArchivedAt is not null)
            {
                string day = job.CompletedAt!.Value.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                return Path.Combine(site.Root, "archive", container, day, jobId);
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"Job {jobId} was not archived.");
    }

    private static async Task<ConversionJob> WaitForAsync(PortalFactory site, string jobId, JobState state)
    {
        JobStore store = site.Services.GetRequiredService<JobStore>();
        for (int i = 0; i < 200; i++)
        {
            ConversionJob? job = await store.GetAsync(jobId);
            if (job?.State == state)
            {
                return job;
            }

            await Task.Delay(50);
        }

        ConversionJob? last = await store.GetAsync(jobId);
        throw new TimeoutException($"Job {jobId} is {last?.State}, expected {state}. Server log:{Environment.NewLine}{site.Log}");
    }

    [GeneratedRegex("\"redirect\":\"/jobs/([0-9a-f]{32})\"")]
    private static partial Regex JsonRedirect();

    [GeneratedRegex("^/jobs/([0-9a-f]{32})$")]
    private static partial Regex JobPath();

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex HiddenToken();

    [GeneratedRegex("data-token=\"([^\"]+)\"")]
    private static partial Regex DataToken();
}
