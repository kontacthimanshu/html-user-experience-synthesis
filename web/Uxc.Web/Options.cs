using System.Globalization;

namespace Uxc.Web;

/// <summary>Site-wide settings (section <c>Portal</c>).</summary>
public sealed class PortalOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Portal";

    /// <summary>The product name shown in the header, page titles and emails.</summary>
    public string BrandName { get; set; } = "SoMockup";

    /// <summary>Where customers can write to; also receives Contact Us messages.</summary>
    public string SupportEmail { get; set; } = "support@example.com";

    /// <summary>The public address of the site (for example <c>https://somockup.com</c>): canonical links, the sitemap, social cards and links in emails.</summary>
    public string PublicBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Permanently redirects pages requested on any other host (for example <c>www.</c> or the bare domain, or the cloud
    /// host name) to <see cref="PublicBaseUrl"/>, so search engines see one address per page.
    /// </summary>
    public bool RedirectToPublicHost { get; set; }

    /// <summary>
    /// False keeps the whole site out of search engines (noindex everywhere, <c>Disallow: /</c>): for a staging copy, or
    /// while the site is reachable only on its cloud host name before the public domain is attached.
    /// </summary>
    public bool AllowIndexing { get; set; } = true;

    /// <summary>The site runs behind a reverse proxy that sets X-Forwarded-For / X-Forwarded-Proto.</summary>
    public bool BehindProxy { get; set; }

    /// <summary>The business name and address shown on the Contact page (payment gateways require one).</summary>
    public string LegalName { get; set; } = string.Empty;

    /// <summary>The postal address shown on the Contact page.</summary>
    public string PostalAddress { get; set; } = string.Empty;

    /// <summary>A support telephone number shown on Contact Us and the policies (payment gateways usually ask for one).</summary>
    public string SupportPhone { get; set; } = string.Empty;

    /// <summary>The business name used in the policies: <see cref="LegalName"/>, or the brand when it is not set.</summary>
    public string BusinessName => string.IsNullOrWhiteSpace(LegalName) ? BrandName : LegalName.Trim();

    /// <summary><see cref="PublicBaseUrl"/> as an absolute http(s) address without a trailing slash, or null when not set.</summary>
    public Uri? BaseUri =>
        Uri.TryCreate(PublicBaseUrl.Trim().TrimEnd('/'), UriKind.Absolute, out Uri? u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment)
            ? u
            : null;
}

/// <summary>An amount in a currency's smallest unit (500 USD = USD 5.00; 50000 INR = ₹500.00).</summary>
public sealed record Price(int AmountMinorUnits, string Currency)
{
    /// <summary>The price as shown to customers: <c>USD 5</c>, <c>₹500</c>.</summary>
    public string Display
    {
        get
        {
            decimal major = AmountMinorUnits / 100m;
            string amount = major == decimal.Truncate(major)
                ? major.ToString("0", CultureInfo.InvariantCulture)
                : major.ToString("0.00", CultureInfo.InvariantCulture);
            return string.Equals(Currency, "INR", StringComparison.OrdinalIgnoreCase) ? $"₹{amount}" : $"{Currency} {amount}";
        }
    }

    /// <summary>True for Indian rupees, which Indian cards, UPI, netbanking and wallets can pay.</summary>
    public bool IsRupees => string.Equals(Currency, "INR", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public override string ToString() => Display;
}

/// <summary>A price for customers in one country (section <c>Pricing:Countries:&lt;country&gt;</c>).</summary>
public sealed class CountryPrice
{
    /// <summary>The price in the currency's smallest unit.</summary>
    public int AmountMinorUnits { get; set; }

    /// <summary>The ISO 4217 currency code.</summary>
    public string Currency { get; set; } = "INR";

    /// <summary>
    /// The price of a page bought as it is, below the guarantee, in the same currency; 0 charges
    /// <see cref="AmountMinorUnits"/>.
    /// </summary>
    public int AsIsAmountMinorUnits { get; set; }
}

/// <summary>
/// The price of one conversion (section <c>Pricing</c>): one default price, plus prices for particular billing countries.
/// India is charged in rupees because Indian cards and UPI generally cannot pay an order in a foreign currency.
/// </summary>
public sealed class PricingOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Pricing";

    /// <summary>The default price in the currency's smallest unit (500 = USD 5.00).</summary>
    public int AmountMinorUnits { get; set; } = 500;

    /// <summary>The default ISO 4217 currency code. USD needs international payments enabled on the Razorpay account.</summary>
    public string Currency { get; set; } = "USD";

    /// <summary>
    /// The default price of a page bought as it is, below the guarantee (400 = USD 4.00, one dollar less); 0 charges
    /// <see cref="AmountMinorUnits"/>.
    /// </summary>
    public int AsIsAmountMinorUnits { get; set; } = 400;

    /// <summary>Prices for customers whose billing country (wizard step 1) is the key, for example <c>India</c>.</summary>
    public Dictionary<string, CountryPrice> Countries { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The default price.</summary>
    public Price Default => new(AmountMinorUnits, Currency);

    /// <summary>The default price as shown to customers, for example <c>USD 5</c>.</summary>
    public string Display => Default.Display;

    /// <summary>The price for a customer billed in <paramref name="country"/> (the default when it has no price of its own).</summary>
    public Price For(string? country)
    {
        string key = (country ?? string.Empty).Trim();
        foreach ((string name, CountryPrice price) in Countries)
        {
            if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase))
            {
                return new Price(price.AmountMinorUnits, price.Currency);
            }
        }

        return Default;
    }

    /// <summary>The price of a page bought as it is, below the guarantee, for a customer billed in <paramref name="country"/>.</summary>
    public Price ForAsIs(string? country)
    {
        string key = (country ?? string.Empty).Trim();
        foreach ((string name, CountryPrice price) in Countries)
        {
            if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase))
            {
                return new Price(price.AsIsAmountMinorUnits > 0 ? price.AsIsAmountMinorUnits : price.AmountMinorUnits, price.Currency);
            }
        }

        return new Price(AsIsAmountMinorUnits > 0 ? AsIsAmountMinorUnits : AmountMinorUnits, Currency);
    }

    /// <summary>The price for <paramref name="country"/>: <see cref="ForAsIs"/> when <paramref name="asIs"/>, otherwise <see cref="For"/>.</summary>
    public Price For(string? country, bool asIs) => asIs ? ForAsIs(country) : For(country);

    /// <summary>The as-is prices in one line, for example <c>USD 4 (₹400 in India)</c>.</summary>
    public string AsIsSummary
    {
        get
        {
            string regional = string.Join(", ", Countries.Select(c => $"{ForAsIs(c.Key).Display} in {c.Key}"));
            string main = ForAsIs(null).Display;
            return regional.Length == 0 ? main : $"{main} ({regional})";
        }
    }

    /// <summary>The prices in one line, for example <c>USD 5 per mock-up (₹500 in India)</c>.</summary>
    public string Summary
    {
        get
        {
            string regional = string.Join(", ", Countries.Select(c => $"{new Price(c.Value.AmountMinorUnits, c.Value.Currency).Display} in {c.Key}"));
            return regional.Length == 0 ? $"{Display} per mock-up" : $"{Display} per mock-up ({regional})";
        }
    }
}

/// <summary>How mock-ups are converted (section <c>Conversion</c>).</summary>
public sealed class ConversionOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Conversion";

    /// <summary>The lowest fidelity the guarantee may be configured to (95%).</summary>
    public const double GuaranteedMinimum = 0.95;

    /// <summary>The highest fidelity the guarantee may be configured to (99.9%).</summary>
    public const double GuaranteedMaximum = 0.999;

    /// <summary>
    /// The uxc executable (<c>uxc.exe</c> / <c>uxc</c>, or <c>dotnet</c> with <see cref="PrefixArguments"/> naming
    /// <c>uxc.dll</c>). Empty: the Release (then Debug) build of src/Uxc.Cli in the repository holding the portal.
    /// </summary>
    public string Executable { get; set; } = string.Empty;

    /// <summary>Arguments placed before <c>generate</c> (for example the path of <c>uxc.dll</c> when running through <c>dotnet</c>).</summary>
    public List<string> PrefixArguments { get; set; } = [];

    /// <summary>
    /// The visual similarity a conversion must reach to be sold: from <see cref="GuaranteedMinimum"/> to
    /// <see cref="GuaranteedMaximum"/>, in whole tenths of a percent (0.95, 0.985, 0.999), so the advertised
    /// <see cref="Bar"/> is exactly the number checked.
    /// </summary>
    public double FidelityThreshold { get; set; } = GuaranteedMinimum;

    /// <summary>The configured bar as customers see it on every page: <c>95%</c>, <c>98.5%</c>, <c>99.9%</c>.</summary>
    public string Bar => Label(FidelityThreshold);

    /// <summary>Whether <see cref="FidelityThreshold"/> is in range and a whole tenth of a percent.</summary>
    public bool ThresholdValid =>
        FidelityThreshold >= GuaranteedMinimum - 1e-9 && FidelityThreshold <= GuaranteedMaximum + 1e-9
        && Math.Abs(FidelityThreshold * 1000 - Math.Round(FidelityThreshold * 1000)) < 1e-6;

    /// <summary>A threshold as a percentage with at most one decimal: 0.95 → <c>95%</c>, 0.999 → <c>99.9%</c>.</summary>
    public static string Label(double threshold) =>
        (Math.Round(threshold * 1000) / 10).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";

    /// <summary>The longest one conversion may run before it is killed.</summary>
    public int TimeoutMinutes { get; set; } = 10;

    /// <summary>How many conversions run at once (each can use gigabytes of memory on large mock-ups).</summary>
    public int MaxConcurrent { get; set; } = 1;

    /// <summary>How many uploads may wait for a converter; further uploads are turned away until there is room.</summary>
    public int MaxQueueLength { get; set; } = 25;

    /// <summary>The largest accepted upload.</summary>
    public long MaxUploadBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>The widest accepted image.</summary>
    public int MaxWidth { get; set; } = 4096;

    /// <summary>The tallest accepted image.</summary>
    public int MaxHeight { get; set; } = 8192;

    /// <summary>The largest accepted image area in pixels.</summary>
    public long MaxPixels { get; set; } = 12_000_000;
}

/// <summary>The Razorpay payment gateway (section <c>Razorpay</c>).</summary>
public sealed class RazorpayOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Razorpay";

    /// <summary><c>Live</c> (real Razorpay API; test keys work too) or <c>Simulated</c> (Development only: no gateway).</summary>
    public string Mode { get; set; } = "Live";

    /// <summary>The public key id (rzp_live_… or rzp_test_…).</summary>
    public string KeyId { get; set; } = string.Empty;

    /// <summary>The secret key. Keep it out of source control (user secrets or environment variables).</summary>
    public string KeySecret { get; set; } = string.Empty;

    /// <summary>The webhook secret set in the Razorpay dashboard for <c>/webhooks/razorpay</c>.</summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>The API base address.</summary>
    public string ApiBaseUrl { get; set; } = "https://api.razorpay.com/";

    /// <summary>The checkout theme colour.</summary>
    public string ThemeColor { get; set; } = "#0d6efd";

    /// <summary>True when payments are simulated (Development only).</summary>
    public bool Simulated => string.Equals(Mode, "Simulated", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when real payments can be taken.</summary>
    public bool Configured => !string.IsNullOrWhiteSpace(KeyId) && !string.IsNullOrWhiteSpace(KeySecret);
}

/// <summary>Outgoing email (section <c>Email</c>).</summary>
public sealed class EmailOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Email";

    /// <summary>The Azure Communication Services mode.</summary>
    public const string AzureCommunicationServicesMode = "AzureCommunicationServices";

    /// <summary>
    /// The largest attachment sent through Azure Communication Services. Azure limits a whole email to 10 MB by default,
    /// and an attachment grows by a third when encoded; larger packages are sent as a download link.
    /// </summary>
    public const long AzureCommunicationServicesMaxAttachmentBytes = 7 * 1024 * 1024;

    /// <summary>
    /// <c>AzureCommunicationServices</c> (Azure Communication Services Email, signed in with the managed identity),
    /// <c>Smtp</c> (any SMTP relay), or <c>PickupDirectory</c> (writes .eml files; for development and tests).
    /// </summary>
    public string Mode { get; set; } = "Smtp";

    /// <summary>
    /// Azure Communication Services: the resource's endpoint, for example
    /// <c>https://somockup-mail.unitedstates.communication.azure.com</c>; the managed identity signs in to it.
    /// </summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Azure Communication Services: a connection string (holds an access key) instead of the managed identity; for testing.</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>The SMTP host.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>The SMTP port.</summary>
    public int Port { get; set; } = 587;

    /// <summary>Use TLS (STARTTLS) for SMTP.</summary>
    public bool EnableSsl { get; set; } = true;

    /// <summary>The SMTP user name (empty: no authentication).</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>The SMTP password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>The sender address.</summary>
    public string From { get; set; } = "no-reply@somockup.com";

    /// <summary>The sender's display name (SMTP; with Azure Communication Services it is set on the MailFrom address in Azure).</summary>
    public string FromName { get; set; } = "SoMockup";

    /// <summary>Where <c>PickupDirectory</c> mode writes messages (relative to the storage root).</summary>
    public string PickupDirectory { get; set; } = "mail";

    /// <summary>Deliverables larger than this are sent as a download link instead of an attachment.</summary>
    public long MaxAttachmentBytes { get; set; } = 15 * 1024 * 1024;

    /// <summary>True when mail goes through Azure Communication Services.</summary>
    public bool AzureCommunicationServices => string.Equals(Mode, AzureCommunicationServicesMode, StringComparison.OrdinalIgnoreCase);

    /// <summary><see cref="MaxAttachmentBytes"/>, capped at what the chosen service accepts.</summary>
    public long EffectiveMaxAttachmentBytes =>
        AzureCommunicationServices ? Math.Min(MaxAttachmentBytes, AzureCommunicationServicesMaxAttachmentBytes) : MaxAttachmentBytes;

    /// <summary>How many times a failed delivery is retried.</summary>
    public int MaxDeliveryAttempts { get; set; } = 5;
}

/// <summary>Where jobs are kept (section <c>Storage</c>).</summary>
public sealed class StorageOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Storage";

    /// <summary>The data directory (relative to the content root unless absolute).</summary>
    public string Root { get; set; } = "App_Data";

    /// <summary>Jobs (uploads, outputs, deliverables) older than this are deleted.</summary>
    public int RetentionDays { get; set; } = 7;
}

/// <summary>
/// The conversion archive (section <c>Archive</c>): every finished conversion is written to the <c>successful</c> or
/// <c>failures</c> container, in a folder per day (<c>yyyy-MM-dd</c>, UTC) and a sub-folder per job.
/// </summary>
public sealed class ArchiveOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Archive";

    /// <summary><c>AzureBlob</c>, <c>FileSystem</c> (same layout on local disk; for development and tests) or <c>None</c>.</summary>
    public string Mode { get; set; } = "AzureBlob";

    /// <summary>The storage account connection string (or leave empty and use <see cref="AccountUrl"/>).</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// The blob endpoint (for example <c>https://myaccount.blob.core.windows.net</c>), authenticated with
    /// DefaultAzureCredential (managed identity in Azure, your developer login locally). Used when there is no connection string.
    /// </summary>
    public string AccountUrl { get; set; } = string.Empty;

    /// <summary>The container for conversions below the guarantee or that failed.</summary>
    public string FailuresContainer { get; set; } = "failures";

    /// <summary>The container for conversions that met the guarantee (holds the real HTML packages).</summary>
    public string SuccessfulContainer { get; set; } = "successful";

    /// <summary>Where <c>FileSystem</c> mode writes (relative to the storage root unless absolute).</summary>
    public string LocalRoot { get; set; } = "archive";

    /// <summary>How many times a failed archive upload is retried.</summary>
    public int MaxAttempts { get; set; } = 8;

    /// <summary>True when archiving is on.</summary>
    public bool Enabled => !string.Equals(Mode, "None", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when archiving goes to Azure Blob Storage.</summary>
    public bool Azure => string.Equals(Mode, "AzureBlob", StringComparison.OrdinalIgnoreCase);
}
