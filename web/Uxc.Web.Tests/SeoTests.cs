using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Uxc.Web.Models;
using Uxc.Web.Services;

namespace Uxc.Web.Tests;

/// <summary>Search-engine and social-sharing behaviour: metadata, robots rules, sitemap, structured data, examples.</summary>
public sealed partial class SeoTests
{
    private const string Base = "https://portal.test";   // Portal:PublicBaseUrl in PortalFactory

    [Fact]
    public async Task Robots_txt_lets_crawlers_in_and_names_the_sitemap()
    {
        using PortalFactory site = new(simulated: true);
        HttpResponseMessage r = await site.CreateClient().GetAsync(new Uri("/robots.txt", UriKind.Relative));
        string text = await r.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/plain", r.Content.Headers.ContentType?.MediaType);
        Assert.Contains("User-agent: *", text, StringComparison.Ordinal);
        Assert.Contains("Disallow: /webhooks/", text, StringComparison.Ordinal);
        Assert.Contains($"Sitemap: {Base}/sitemap.xml", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Disallow: /jobs", text, StringComparison.Ordinal);   // they carry noindex instead
    }

    [Fact]
    public async Task Sitemap_lists_exactly_the_public_pages_at_the_public_address()
    {
        using PortalFactory site = new(simulated: true);
        HttpResponseMessage r = await site.CreateClient().GetAsync(new Uri("/sitemap.xml", UriKind.Relative));
        XDocument xml = XDocument.Parse(await r.Content.ReadAsStringAsync());
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";

        Assert.Equal("application/xml", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            ["/", "/examples", "/faq", "/about", "/contact", "/terms", "/privacy", "/refunds", "/delivery"],
            xml.Root!.Elements(ns + "url").Select(u => u.Element(ns + "loc")!.Value[Base.Length..]));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/examples")]
    [InlineData("/faq")]
    [InlineData("/about")]
    [InlineData("/contact")]
    [InlineData("/terms")]
    [InlineData("/privacy")]
    [InlineData("/refunds")]
    [InlineData("/delivery")]
    public async Task Public_pages_have_canonical_social_and_structured_data(string path)
    {
        using PortalFactory site = new(simulated: true);
        HttpResponseMessage r = await site.CreateClient().GetAsync(new Uri(path, UriKind.Relative));
        string html = await r.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.False(r.Headers.Contains("X-Robots-Tag"));
        Assert.DoesNotContain("noindex", html, StringComparison.Ordinal);
        Assert.Equal(Base + path, Meta(html, "link", "rel", "canonical", "href"));
        Assert.Equal(Base + path, Meta(html, "meta", "property", "og:url"));
        Assert.Equal($"{Base}/img/og-card.png", Meta(html, "meta", "property", "og:image"));
        Assert.Equal("summary_large_image", Meta(html, "meta", "name", "twitter:card"));
        string description = Meta(html, "meta", "name", "description")!;
        Assert.InRange(description.Length, 70, 200);
        Assert.Single(Regex.Matches(html, "<h1[ >]"));

        foreach (JsonDocument data in JsonLd(html))
        {
            using (data)
            {
                Assert.Contains("schema.org", data.RootElement.GetRawText(), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task Every_public_page_has_its_own_title_and_description()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        List<(string Title, string Description)> pages = [];
        foreach (string path in SiteUrls.IndexablePages)
        {
            string html = await client.GetStringAsync(new Uri(path, UriKind.Relative));
            pages.Add((TitleOf(html), Meta(html, "meta", "name", "description")!));
        }

        Assert.Equal(pages.Count, pages.Select(p => p.Title).Distinct().Count());
        Assert.Equal(pages.Count, pages.Select(p => p.Description).Distinct().Count());
        Assert.All(pages, p => Assert.InRange(p.Title.Length, 10, 75));
    }

    [Fact]
    public async Task Landing_page_publishes_the_price_and_the_guarantee_as_structured_data()
    {
        using PortalFactory site = new(simulated: true);
        string html = await site.CreateClient().GetStringAsync(new Uri("/", UriKind.Relative));
        using JsonDocument data = Assert.Single(JsonLd(html));
        JsonElement app = data.RootElement.GetProperty("@graph").EnumerateArray()
            .Single(e => e.GetProperty("@type").GetString() == "WebApplication");
        JsonElement[] offers = [.. app.GetProperty("offers").EnumerateArray()];
        JsonElement offer = offers[0];
        JsonElement india = Assert.Single(offers, o => o.TryGetProperty("eligibleRegion", out _));

        Assert.Equal("5.00", offer.GetProperty("price").GetString());
        Assert.Equal("USD", offer.GetProperty("priceCurrency").GetString());
        Assert.Contains("95%", offer.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Equal("500.00", india.GetProperty("price").GetString());
        Assert.Equal("INR", india.GetProperty("priceCurrency").GetString());
        Assert.Equal("India", india.GetProperty("eligibleRegion").GetProperty("name").GetString());
        Assert.Contains("95% fidelity guaranteed or no money is taken", html, StringComparison.Ordinal);
        Assert.False(app.TryGetProperty("aggregateRating", out _));   // no made-up ratings

        JsonElement website = data.RootElement.GetProperty("@graph").EnumerateArray().Single(e => e.GetProperty("@type").GetString() == "WebSite");
        Assert.Equal("SoMockup", website.GetProperty("name").GetString());
        Assert.Equal("portal.test", website.GetProperty("alternateName").GetString());
    }

    [Fact]
    public async Task A_site_that_may_not_be_indexed_says_so_everywhere()
    {
        using PortalFactory factory = new(simulated: true);
        using WebApplicationFactory<Program> site = factory.WithWebHostBuilder(b => b.UseSetting("Portal:AllowIndexing", "false"));
        HttpClient client = site.CreateClient();

        HttpResponseMessage home = await client.GetAsync(new Uri("/", UriKind.Relative));
        string html = await home.Content.ReadAsStringAsync();
        string robots = await client.GetStringAsync(new Uri("/robots.txt", UriKind.Relative));

        Assert.Equal("noindex, nofollow", string.Join(",", home.Headers.GetValues("X-Robots-Tag")));
        Assert.Contains("<meta name=\"robots\" content=\"noindex, nofollow\" />", html, StringComparison.Ordinal);
        Assert.DoesNotContain("rel=\"canonical\"", html, StringComparison.Ordinal);
        Assert.Contains("Disallow: /\n", robots, StringComparison.Ordinal);
        Assert.DoesNotContain("Sitemap:", robots, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_probe_answers_and_is_never_indexed()
    {
        using PortalFactory site = new(simulated: true);
        HttpResponseMessage r = await site.CreateClient().GetAsync(new Uri("/healthz", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("ok", await r.Content.ReadAsStringAsync());
        Assert.Equal("noindex, nofollow", string.Join(",", r.Headers.GetValues("X-Robots-Tag")));
    }

    [Fact]
    public async Task Manifest_is_named_after_the_brand()
    {
        using PortalFactory site = new(simulated: true);
        using JsonDocument manifest = JsonDocument.Parse(await site.CreateClient().GetStringAsync(new Uri("/site.webmanifest", UriKind.Relative)));

        Assert.Equal("SoMockup", manifest.RootElement.GetProperty("short_name").GetString());
        Assert.Equal(2, manifest.RootElement.GetProperty("icons").GetArrayLength());
    }

    [Fact]
    public void Shipped_settings_serve_somockup_com_on_its_bare_domain()
    {
        string web = Path.Combine(RepositoryRoot(), "web", "Uxc.Web");
        using JsonDocument production = JsonDocument.Parse(File.ReadAllText(Path.Combine(web, "appsettings.json")));
        using JsonDocument development = JsonDocument.Parse(File.ReadAllText(Path.Combine(web, "appsettings.Development.json")));
        JsonElement portal = production.RootElement.GetProperty("Portal");
        JsonElement email = production.RootElement.GetProperty("Email");

        Assert.Equal("https://somockup.com", portal.GetProperty("PublicBaseUrl").GetString());
        Assert.True(portal.GetProperty("RedirectToPublicHost").GetBoolean());   // www.somockup.com → somockup.com
        Assert.Equal("SoMockup", portal.GetProperty("BrandName").GetString());
        Assert.EndsWith("@somockup.com", portal.GetProperty("SupportEmail").GetString(), StringComparison.Ordinal);
        Assert.EndsWith("@somockup.com", email.GetProperty("From").GetString(), StringComparison.Ordinal);
        Assert.False(development.RootElement.GetProperty("Portal").GetProperty("RedirectToPublicHost").GetBoolean());
        Assert.Equal("AzureCommunicationServices", email.GetProperty("Mode").GetString());   // managed identity in App Service
        Assert.Equal("", email.GetProperty("ConnectionString").GetString());                // no keys in the repository
        Assert.Equal("PickupDirectory", development.RootElement.GetProperty("Email").GetProperty("Mode").GetString());
    }

    [Fact]
    public async Task Faq_structured_data_matches_the_visible_questions()
    {
        using PortalFactory site = new(simulated: true);
        string html = await site.CreateClient().GetStringAsync(new Uri("/faq", UriKind.Relative));
        JsonDocument[] data = JsonLd(html);
        try
        {
            JsonElement faq = data.Select(d => d.RootElement).Single(e => e.ValueKind == JsonValueKind.Object && e.GetProperty("@type").GetString() == "FAQPage");
            string[] questions = [.. faq.GetProperty("mainEntity").EnumerateArray().Select(q => q.GetProperty("name").GetString()!)];
            string[] visible = [.. FaqHeading().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))];

            Assert.True(questions.Length >= 10);
            Assert.Equal(visible, questions);
            Assert.Contains(questions, q => q.Contains("does not reach 95%", StringComparison.Ordinal));
        }
        finally
        {
            foreach (JsonDocument d in data)
            {
                d.Dispose();
            }
        }
    }

    [Fact]
    public async Task Result_and_upload_pages_are_never_indexed()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        string jobId = await PortalFlowTests.UploadAsync(client, "shot.png", Images.Png(640, 480));

        foreach (string path in new[] { $"/jobs/{jobId}", $"/jobs/{jobId}/status", "/upload" })
        {
            HttpResponseMessage r = await client.GetAsync(new Uri(path, UriKind.Relative));
            Assert.Equal("noindex, nofollow", string.Join(",", r.Headers.GetValues("X-Robots-Tag")));
            string body = await r.Content.ReadAsStringAsync();
            Assert.DoesNotContain("rel=\"canonical\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("og:image", body, StringComparison.Ordinal);
        }

        string page = await client.GetStringAsync(new Uri($"/jobs/{jobId}", UriKind.Relative));
        Assert.Contains("<meta name=\"robots\" content=\"noindex, nofollow\" />", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_pages_return_404_and_are_not_indexed()
    {
        using PortalFactory site = new(simulated: true);
        HttpResponseMessage r = await site.CreateClient().GetAsync(new Uri("/no-such-page", UriKind.Relative));
        string html = await r.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);   // a real 404, not a "soft 404" page with status 200
        Assert.Contains("noindex", html, StringComparison.Ordinal);
        Assert.DoesNotContain("rel=\"canonical\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_differently_cased_address_names_the_lowercase_page_as_canonical()
    {
        using PortalFactory site = new(simulated: true);
        string html = await site.CreateClient().GetStringAsync(new Uri("/About", UriKind.Relative));

        Assert.Equal($"{Base}/about", Meta(html, "link", "rel", "canonical", "href"));
    }

    [Fact]
    public async Task Other_host_names_are_redirected_to_the_public_address_except_the_webhook()
    {
        using PortalFactory factory = new(simulated: true);
        using WebApplicationFactory<Program> site = factory.WithWebHostBuilder(b => b.UseSetting("Portal:RedirectToPublicHost", "true"));
        HttpClient client = site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("http://www.portal.test") });

        HttpResponseMessage page = await client.GetAsync(new Uri("/faq?x=1", UriKind.Relative));
        Assert.Equal(HttpStatusCode.MovedPermanently, page.StatusCode);
        Assert.Equal($"{Base}/faq?x=1", page.Headers.Location!.AbsoluteUri);

        using StringContent body = new("{}");
        HttpResponseMessage webhook = await client.PostAsync(new Uri("/webhooks/razorpay", UriKind.Relative), body);
        Assert.NotEqual(HttpStatusCode.MovedPermanently, webhook.StatusCode);

        HttpResponseMessage health = await client.GetAsync(new Uri("/healthz", UriKind.Relative));   // probes use the host's own name
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        HttpClient canonical = site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri(Base) });
        Assert.Equal(HttpStatusCode.OK, (await canonical.GetAsync(new Uri("/faq", UriKind.Relative))).StatusCode);

        // Behind a TLS-terminating proxy the app sees http on the right host: no redirect loop.
        HttpClient proxied = site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("http://portal.test:8080") });
        Assert.Equal(HttpStatusCode.OK, (await proxied.GetAsync(new Uri("/faq", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task Examples_page_shows_every_measured_example_with_its_images()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        IReadOnlyList<Example> examples = ((ExampleCatalog)site.Services.GetService(typeof(ExampleCatalog))!).All;
        string html = await client.GetStringAsync(new Uri("/examples", UriKind.Relative));

        Assert.NotEmpty(examples);
        Assert.Contains(examples, e => e.Passed);
        Assert.Contains(examples, e => !e.Passed);   // the page also shows what falls short, and that it is not charged
        foreach (Example e in examples)
        {
            Assert.Contains(WebUtility.HtmlEncode(e.Title), html, StringComparison.Ordinal);
            Assert.Contains($"{FidelityAssessor.Percent(e.Similarity)} fidelity", html, StringComparison.Ordinal);
            Assert.Equal(e.Passed, e.Similarity >= ConversionOptions.GuaranteedMinimum && e.Reason is null);
            foreach (string file in e.Live ? new[] { "mockup.png", "render.png", "live/index.html" } : ["mockup.png", "render.png"])
            {
                HttpResponseMessage r = await client.GetAsync(new Uri($"{e.Folder}/{file}", UriKind.Relative));
                Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            }
        }

        Example live = examples.First(e => e.Live);
        HttpResponseMessage demo = await client.GetAsync(new Uri($"{live.Folder}/live/index.html", UriKind.Relative));
        Assert.Equal("noindex, nofollow", string.Join(",", demo.Headers.GetValues("X-Robots-Tag")));
        Assert.Contains("/lib/bootstrap/bootstrap.min.css", await demo.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/favicon.ico", "image/x-icon")]
    [InlineData("/favicon.svg", "image/svg+xml")]
    [InlineData("/img/og-card.png", "image/png")]
    [InlineData("/img/apple-touch-icon.png", "image/png")]
    [InlineData("/img/icon-512.png", "image/png")]
    [InlineData("/site.webmanifest", "application/manifest+json")]
    public async Task Icons_card_and_manifest_are_served(string path, string type)
    {
        using PortalFactory site = new(simulated: true);
        HttpResponseMessage r = await site.CreateClient().GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(type, r.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Versioned_static_files_are_cached_for_a_year()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        string html = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        string css = Regex.Match(html, "href=\"(/css/site\\.css\\?v=[^\"]+)\"").Groups[1].Value;

        HttpResponseMessage versioned = await client.GetAsync(new Uri(css, UriKind.Relative));
        HttpResponseMessage plain = await client.GetAsync(new Uri("/img/og-card.png", UriKind.Relative));

        Assert.Equal("public, max-age=31536000, immutable", versioned.Headers.CacheControl!.ToString());
        Assert.Equal("public, max-age=86400", plain.Headers.CacheControl!.ToString());
    }

    [Theory]
    [InlineData("https://mockup.example.com", "https://mockup.example.com/")]
    [InlineData("https://mockup.example.com/", "https://mockup.example.com/")]
    [InlineData("http://localhost:5000", "http://localhost:5000/")]
    [InlineData("mockup.example.com", null)]
    [InlineData("ftp://mockup.example.com", null)]
    [InlineData("https://mockup.example.com/?a=1", null)]
    [InlineData("", null)]
    public void Public_address_must_be_an_absolute_web_address(string configured, string? expected) =>
        Assert.Equal(expected, new PortalOptions { PublicBaseUrl = configured }.BaseUri?.AbsoluteUri);

    [Fact]
    public void India_is_priced_in_rupees_and_everyone_else_in_dollars()
    {
        PricingOptions pricing = new() { Countries = { ["India"] = new CountryPrice { AmountMinorUnits = 50000, Currency = "INR" } } };

        Assert.Equal(new Price(50000, "INR"), pricing.For("India"));
        Assert.Equal(new Price(50000, "INR"), pricing.For(" india "));
        Assert.Equal(new Price(500, "USD"), pricing.For("United Kingdom"));
        Assert.Equal(new Price(500, "USD"), pricing.For(null));
        Assert.Equal("\u20b9500", pricing.For("India").Display);
        Assert.Equal("USD 5", pricing.For("Germany").Display);
        Assert.Equal("USD 5 per mock-up (\u20b9500 in India)", pricing.Summary);
        Assert.Equal("USD 5 per mock-up", new PricingOptions().Summary);
    }

    [Theory]
    [InlineData("/terms", "Terms &amp; Conditions", "laws of India")]
    [InlineData("/privacy", "Privacy Policy", "for 7 days")]
    [InlineData("/refunds", "Refund &amp; Cancellation Policy", "Duplicate payment")]
    [InlineData("/delivery", "Shipping &amp; Delivery Policy", "Nothing is shipped physically")]
    public async Task Policy_pages_show_the_business_and_its_contacts(string path, string title, string text)
    {
        using PortalFactory factory = new(simulated: true);
        using WebApplicationFactory<Program> site = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Portal:LegalName", "SoMockup Technologies");
            b.UseSetting("Portal:PostalAddress", "1 MG Road, Bengaluru 560001, India");
            b.UseSetting("Portal:SupportPhone", "+91 80 0000 0000");
        });
        string html = WebUtility.HtmlDecode(await site.CreateClient().GetStringAsync(new Uri(path, UriKind.Relative)));

        Assert.Contains($"<h1 class=\"h2 mb-1\">{WebUtility.HtmlDecode(title)}</h1>", html, StringComparison.Ordinal);
        Assert.Contains(text, html, StringComparison.Ordinal);
        Assert.Contains("SoMockup Technologies", html, StringComparison.Ordinal);
        Assert.Contains("1 MG Road, Bengaluru 560001, India", html, StringComparison.Ordinal);
        Assert.Contains("+91 80 0000 0000", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/refunds\"", html, StringComparison.Ordinal);   // in the footer of every page
        Assert.Contains("Last updated 27 November 2026", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_upload_step_asks_to_accept_the_terms_and_shows_the_price_for_the_customer()
    {
        using PortalFactory site = new(simulated: true);
        HttpClient client = site.CreateClient();
        string upload = await (await PortalFlowTests.DetailsAsync(client, country: "India")).Content.ReadAsStringAsync();

        Assert.Contains("href=\"/terms\"", upload, StringComparison.Ordinal);
        Assert.Contains("href=\"/refunds\"", upload, StringComparison.Ordinal);
        Assert.Contains("I pay \u20b9500 only if it", upload, StringComparison.Ordinal);
    }

    [Fact]
    public void Structured_data_cannot_break_out_of_its_script_element()
    {
        PortalOptions portal = new() { BrandName = "</script><script>alert(1)</script>" };
        string json = JsonSerializer.Serialize(StructuredData.Home(Base, portal, new PricingOptions(), new ConversionOptions(), "<b>&</b>"));

        Assert.DoesNotContain("<", json, StringComparison.Ordinal);
        Assert.DoesNotContain(">", json, StringComparison.Ordinal);
        Assert.DoesNotContain("support@example.com", json, StringComparison.Ordinal);   // the placeholder address is not published
    }

    [Fact]
    public void Faq_answers_follow_the_configured_price_and_limits()
    {
        IReadOnlyList<FaqEntry> faq = Faq.Entries(
            new PricingOptions { AmountMinorUnits = 550, Currency = "EUR" },
            new ConversionOptions { MaxUploadBytes = 5 * 1024 * 1024, MaxWidth = 2000, MaxHeight = 3000, MaxPixels = 6_000_000 },
            new StorageOptions { RetentionDays = 3 },
            "Brand");
        string all = string.Join("\n", faq.SelectMany(e => e.Answer));

        Assert.Contains("EUR 5.50 per mock-up", all, StringComparison.Ordinal);
        Assert.Contains("up to 5 MB, 2000 × 3000 pixels and 6 megapixels", all, StringComparison.Ordinal);
        Assert.Contains("for 3 days", all, StringComparison.Ordinal);
        Assert.Equal(faq.Count, faq.Select(e => e.Id).Distinct().Count());
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Uxc.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Uxc.slnx not found above the test output.");
    }

    private static string TitleOf(string html) => WebUtility.HtmlDecode(Regex.Match(html, "<title>([^<]*)</title>").Groups[1].Value);

    /// <summary>The value of <paramref name="valueAttribute"/> on the first <paramref name="tag"/> whose <paramref name="keyAttribute"/> is <paramref name="key"/>.</summary>
    private static string? Meta(string html, string tag, string keyAttribute, string key, string valueAttribute = "content")
    {
        foreach (Match m in Regex.Matches(html, $"<{tag}\\s[^>]*>"))
        {
            if (m.Value.Contains($"{keyAttribute}=\"{key}\"", StringComparison.Ordinal))
            {
                Match v = Regex.Match(m.Value, $"{valueAttribute}=\"([^\"]*)\"");
                return v.Success ? WebUtility.HtmlDecode(v.Groups[1].Value) : null;
            }
        }

        return null;
    }

    private static JsonDocument[] JsonLd(string html)
    {
        List<JsonDocument> documents = [];
        foreach (Match m in JsonLdScript().Matches(html))
        {
            using JsonDocument parsed = JsonDocument.Parse(m.Groups[1].Value);
            if (parsed.RootElement.ValueKind == JsonValueKind.Array)
            {
                documents.AddRange(parsed.RootElement.EnumerateArray().Select(e => JsonDocument.Parse(e.GetRawText())));
            }
            else
            {
                documents.Add(JsonDocument.Parse(m.Groups[1].Value));
            }
        }

        return [.. documents];
    }

    [GeneratedRegex("<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex JsonLdScript();

    [GeneratedRegex("<h2 class=\"h5\" id=\"[a-z-]+-q\">([^<]*)</h2>")]
    private static partial Regex FaqHeading();
}
