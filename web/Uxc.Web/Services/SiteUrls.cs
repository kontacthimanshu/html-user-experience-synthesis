using Microsoft.Extensions.Options;

namespace Uxc.Web.Services;

/// <summary>
/// Absolute addresses of the site's pages, for canonical links, the sitemap, social cards and structured data. They are
/// built from <see cref="PortalOptions.PublicBaseUrl"/>; the request's own host is used only when that is not set
/// (Development), because a Host header is chosen by the client.
/// </summary>
public sealed class SiteUrls(IOptions<PortalOptions> portal)
{
    /// <summary>The public pages, in the order the sitemap lists them.</summary>
    public static readonly IReadOnlyList<string> IndexablePages = ["/", "/examples", "/faq", "/about", "/contact", "/terms", "/privacy", "/refunds", "/delivery"];

    /// <summary>
    /// Paths that must never appear in search results: a customer's result and payment pages, the upload step, the
    /// webhook, the error page and the health probe. They are not blocked in robots.txt, because a crawler that may not
    /// fetch a page never sees its noindex and can still list the bare address.
    /// </summary>
    private static readonly string[] PrivatePrefixes = ["/jobs", "/upload", "/webhooks", "/error", PortalSetup.HealthPath];

    /// <summary>The site's base address, without a trailing slash (for example <c>https://somockup.com</c>).</summary>
    public string Base(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return portal.Value.BaseUri is Uri configured
            ? configured.AbsoluteUri.TrimEnd('/')
            : $"{request.Scheme}://{request.Host.ToUriComponent()}{request.PathBase.ToUriComponent()}".TrimEnd('/');
    }

    /// <summary>The absolute address of <paramref name="path"/> (which starts with <c>/</c>).</summary>
    public string Absolute(HttpRequest request, string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Base(request) + (path.StartsWith('/') ? path : "/" + path);
    }

    /// <summary>True when the page at <paramref name="path"/> must not be indexed.</summary>
    public static bool IsPrivate(PathString path) =>
        PrivatePrefixes.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase))
        || (path.StartsWithSegments("/examples", StringComparison.OrdinalIgnoreCase)
            && path.Value!.Contains("/live/", StringComparison.OrdinalIgnoreCase));   // the generated demo pages
}
