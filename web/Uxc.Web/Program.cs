using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using Uxc.Web;
using Uxc.Web.Services;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddPortal(builder.Configuration, builder.Environment);

WebApplication app = builder.Build();
app.UsePortal();
app.Run();

/// <summary>The program (public so integration tests can host it).</summary>
public partial class Program;

namespace Uxc.Web
{
    /// <summary>The portal's rate-limit policies and request ceiling.</summary>
    public static class RateLimits
    {
        /// <summary>Uploads per client address.</summary>
        public const string Uploads = "uploads";

        /// <summary>Contact Us messages per client address.</summary>
        public const string Contact = "contact";

        /// <summary>Job pages, polling and payment calls per client address.</summary>
        public const string Pages = "pages";

        /// <summary>The largest request body anywhere (the configured upload limit applies on top, in UploadValidator).</summary>
        public const long MaxRequestBytes = 25 * 1024 * 1024;
    }

    /// <summary>Service registration and the request pipeline.</summary>
    public static class PortalSetup
    {
        /// <summary>The liveness probe for a load balancer or App Service health check.</summary>
        public const string HealthPath = "/healthz";

        /// <summary>Registers the portal's services and checks its configuration.</summary>
        public static IServiceCollection AddPortal(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
        {
            services.AddOptions<PortalOptions>().Bind(configuration.GetSection(PortalOptions.Section))
                .Validate(p => string.IsNullOrWhiteSpace(p.PublicBaseUrl) || p.BaseUri is not null,
                    "Portal:PublicBaseUrl must be an absolute http(s) address such as https://somockup.com.")
                .Validate(p => p.BaseUri is not null || environment.IsDevelopment(),
                    "Portal:PublicBaseUrl is required outside Development: canonical links, the sitemap and email links are built from it.")
                .Validate(p => !p.RedirectToPublicHost || p.BaseUri is not null, "Portal:RedirectToPublicHost needs Portal:PublicBaseUrl.")
                .ValidateOnStart();
            services.AddOptions<PricingOptions>().Bind(configuration.GetSection(PricingOptions.Section))
                .Validate(p => p.AmountMinorUnits > 0 && p.Currency.Length == 3, "Pricing needs a positive amount and an ISO 4217 currency.")
                .Validate(p => p.Countries.Values.All(c => c.AmountMinorUnits > 0 && c.Currency.Length == 3),
                    "Every Pricing:Countries entry needs a positive AmountMinorUnits and an ISO 4217 Currency.")
                .Validate(p => p.AsIsAmountMinorUnits >= 0 && p.AsIsAmountMinorUnits <= p.AmountMinorUnits
                        && p.Countries.Values.All(c => c.AsIsAmountMinorUnits >= 0 && c.AsIsAmountMinorUnits <= c.AmountMinorUnits),
                    "Pricing AsIsAmountMinorUnits (a page bought below the guarantee) must be between 0 (the full price) and the full price.")
                .ValidateOnStart();
            services.AddOptions<ConversionOptions>().Bind(configuration.GetSection(ConversionOptions.Section))
                .Validate(c => c.ThresholdValid,
                    "Conversion:FidelityThreshold must be between 0.95 and 0.999 (95% to 99.9%), in whole tenths of a percent such as 0.95, 0.985 or 0.999.")
                .Validate(c => c.MaxUploadBytes > 0 && c.MaxUploadBytes <= RateLimits.MaxRequestBytes, "Conversion:MaxUploadBytes must be between 1 byte and 25 MB.")
                .ValidateOnStart();
            services.AddOptions<RazorpayOptions>().Bind(configuration.GetSection(RazorpayOptions.Section))
                .Validate(r => !r.Simulated || environment.IsDevelopment(), "Razorpay:Mode=Simulated is allowed only in the Development environment.")
                .Validate(r => r.Simulated || r.Configured || environment.IsDevelopment(),
                    "Razorpay:KeyId and Razorpay:KeySecret are required outside Development (set them as environment variables or user secrets).")
                .ValidateOnStart();
            services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.Section))
                .Validate(e => e.AzureCommunicationServices || string.Equals(e.Mode, "Smtp", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(e.Mode, "PickupDirectory", StringComparison.OrdinalIgnoreCase),
                    "Email:Mode must be AzureCommunicationServices, Smtp or PickupDirectory.")
                .Validate(e => !string.Equals(e.Mode, "Smtp", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(e.Host),
                    "Email:Host is required when Email:Mode is Smtp.")
                .Validate(e => !e.AzureCommunicationServices || !string.IsNullOrWhiteSpace(e.ConnectionString)
                    || (Uri.TryCreate(e.Endpoint, UriKind.Absolute, out Uri? endpoint) && endpoint.Scheme == Uri.UriSchemeHttps),
                    "Email:Mode=AzureCommunicationServices needs Email:Endpoint (https://<resource>.<geography>.communication.azure.com) or Email:ConnectionString.")
                .Validate(e => System.Net.Mail.MailAddress.TryCreate(e.From, out _), "Email:From must be an email address.")
                .ValidateOnStart();
            services.AddOptions<StorageOptions>().Bind(configuration.GetSection(StorageOptions.Section));
            services.AddOptions<ArchiveOptions>().Bind(configuration.GetSection(ArchiveOptions.Section))
                .Validate(a => a.Azure || !a.Enabled || string.Equals(a.Mode, "FileSystem", StringComparison.OrdinalIgnoreCase),
                    "Archive:Mode must be AzureBlob, FileSystem or None.")
                .Validate(a => !a.Azure || !string.IsNullOrWhiteSpace(a.ConnectionString) || Uri.IsWellFormedUriString(a.AccountUrl, UriKind.Absolute),
                    "Archive:Mode=AzureBlob needs Archive:ConnectionString or Archive:AccountUrl.")
                .Validate(a => ValidContainer(a.FailuresContainer) && ValidContainer(a.SuccessfulContainer),
                    "Archive container names must be 3-63 lowercase letters, digits or single hyphens.")
                .ValidateOnStart();

            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<JobStore>();
            services.AddSingleton<CustomerDraft>();

            // Keys for the customer-details and antiforgery cookies, kept with the data so a restart does not log
            // customers out of a half-finished wizard.
            StorageOptions storage = configuration.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new StorageOptions();
            services.AddDataProtection()
                .SetApplicationName("Uxc.Web")
                .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(JobStore.ResolveRoot(storage.Root, environment.ContentRootPath), "keys")));
            services.AddSingleton<UploadValidator>();
            services.AddSingleton<SiteUrls>();
            services.AddSingleton<ExampleCatalog>();
            services.AddSingleton<ConversionQueue>();
            services.AddSingleton<DeliveryQueue>();
            services.AddSingleton<IMockupConverter, UxcProcessConverter>();
            services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<IOptions<EmailOptions>>().Value.AzureCommunicationServices
                ? ActivatorUtilities.CreateInstance<AcsEmailSender>(sp)
                : ActivatorUtilities.CreateInstance<SmtpEmailSender>(sp));
            services.AddSingleton<DeliveryService>();
            services.AddSingleton<PaymentService>();
            services.AddSingleton<ArchiveQueue>();
            services.AddSingleton<ArchiveService>();
            services.AddSingleton<IArchiveStore>(sp => sp.GetRequiredService<IOptions<ArchiveOptions>>().Value.Azure
                ? ActivatorUtilities.CreateInstance<AzureBlobArchiveStore>(sp)
                : ActivatorUtilities.CreateInstance<FileSystemArchiveStore>(sp));
            services.AddHttpClient<IRazorpayGateway, RazorpayGateway>();
            services.AddSingleton<ConversionWorker>();
            services.AddHostedService(sp => sp.GetRequiredService<ConversionWorker>());
            services.AddHostedService<DeliveryWorker>();
            services.AddHostedService<RetentionWorker>();
            services.AddHostedService<ArchiveWorker>();

            services.AddControllersWithViews(o => o.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute()));

            // Write non-Latin text (the rupee sign, customers' names) as itself rather than as &#x...; escapes. Characters
            // that matter to HTML (< > & " ') are still escaped.
            services.Configure<Microsoft.Extensions.WebEncoders.WebEncoderOptions>(o =>
                o.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(System.Text.Unicode.UnicodeRanges.All));
            services.AddAntiforgery(o =>
            {
                o.HeaderName = "RequestVerificationToken";
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.Cookie.SameSite = SameSiteMode.Strict;
            });
            services.Configure<KestrelServerOptions>(o => o.Limits.MaxRequestBodySize = RateLimits.MaxRequestBytes);
            services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                o.KnownIPNetworks.Clear();   // Portal:BehindProxy: the proxy is the only way in, so its headers are trusted
                o.KnownProxies.Clear();
            });
            services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(180));

            services.AddRateLimiter(o =>
            {
                o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                o.AddPolicy(RateLimits.Uploads, http => Window(http, permits: 10, TimeSpan.FromHours(1)));
                o.AddPolicy(RateLimits.Contact, http => Window(http, permits: 5, TimeSpan.FromHours(1)));
                o.AddPolicy(RateLimits.Pages, http => Window(http, permits: 300, TimeSpan.FromMinutes(5)));
            });
            return services;
        }

        /// <summary>Builds the request pipeline.</summary>
        public static WebApplication UsePortal(this WebApplication app)
        {
            ArgumentNullException.ThrowIfNull(app);
            if (app.Services.GetRequiredService<IOptions<PortalOptions>>().Value.BehindProxy)
            {
                app.UseForwardedHeaders();
            }

            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/error");
                app.UseHsts();
                app.UseHttpsRedirection();
            }

            PortalOptions portal = app.Services.GetRequiredService<IOptions<PortalOptions>>().Value;
            if (portal.RedirectToPublicHost && portal.BaseUri is Uri canonical)
            {
                app.Use((context, next) => RedirectToCanonicalHost(context, next, canonical));
            }

            app.UseStatusCodePagesWithReExecute("/error");
            app.Use(async (context, next) =>
            {
                IHeaderDictionary h = context.Response.Headers;
                h.XContentTypeOptions = "nosniff";
                h.XFrameOptions = "DENY";
                h["Referrer-Policy"] = "strict-origin-when-cross-origin";
                h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                if (!portal.AllowIndexing || SiteUrls.IsPrivate(context.Request.Path))
                {
                    h["X-Robots-Tag"] = "noindex, nofollow";   // also covers the images and JSON a result page loads
                }

                await next(context).ConfigureAwait(false);
            });
            app.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = file =>
                {
                    // Versioned addresses (asp-append-version adds ?v=<hash>) never change; the rest may, so they are
                    // cached for a day. Search engines rank fast pages higher.
                    file.Context.Response.Headers.CacheControl = file.Context.Request.Query.ContainsKey("v")
                        ? "public, max-age=31536000, immutable"
                        : "public, max-age=86400";
                },
            });
            app.UseRouting();
            app.UseRateLimiter();
            app.MapGet(HealthPath, () => Results.Text("ok"));
            app.MapControllers();
            return app;
        }

        /// <summary>
        /// Sends page requests made on another host name (www or not, the cloud host's own name) to the public address
        /// with a permanent redirect, so each page has one address. The webhook is left alone (Razorpay posts to it),
        /// and so is the health probe (load balancers call it on the host's own name and expect 200).
        /// </summary>
        private static Task RedirectToCanonicalHost(HttpContext context, RequestDelegate next, Uri canonical)
        {
            HttpRequest request = context.Request;
            // Only the host name is compared. Behind a TLS-terminating proxy (App Service, a load balancer) the app sees
            // http on an internal port even for https://somockup.com, and comparing those would redirect forever;
            // http itself is upgraded by the HTTPS redirect and HSTS.
            bool sameHost = string.Equals(request.Host.Host, canonical.Host, StringComparison.OrdinalIgnoreCase);
            if (sameHost || !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
                || request.Path.StartsWithSegments("/webhooks", StringComparison.OrdinalIgnoreCase)
                || request.Path.StartsWithSegments(HealthPath, StringComparison.OrdinalIgnoreCase))
            {
                return next(context);
            }

            string target = canonical.AbsoluteUri.TrimEnd('/') + request.Path.ToUriComponent() + request.QueryString.ToUriComponent();
            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = target;
            return Task.CompletedTask;
        }

        /// <summary>True when <paramref name="name"/> is a valid Azure blob container name.</summary>
        internal static bool ValidContainer(string name) =>
            name.Length is >= 3 and <= 63
            && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
            && char.IsAsciiLetterOrDigit(name[0]) && char.IsAsciiLetterOrDigit(name[^1])
            && !name.Contains("--", StringComparison.Ordinal);

        private static RateLimitPartition<string> Window(HttpContext http, int permits, TimeSpan window) =>
            RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = window,
                QueueLimit = 0,
            });
    }
}
