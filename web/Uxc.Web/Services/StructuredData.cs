using System.Globalization;
using Uxc.Web.Models;

namespace Uxc.Web.Services;

/// <summary>
/// schema.org structured data (JSON-LD) for the public pages. Only facts the site can stand behind go in: no ratings or
/// reviews, which search engines treat as spam when they are not real.
/// </summary>
public static class StructuredData
{
    private const string Context = "https://schema.org";

    /// <summary>The landing page: the web site, the business behind it and the converter with its price.</summary>
    public static object Home(string baseUrl, PortalOptions portal, PricingOptions pricing, ConversionOptions conversion, string description)
    {
        ArgumentNullException.ThrowIfNull(portal);
        ArgumentNullException.ThrowIfNull(pricing);
        ArgumentNullException.ThrowIfNull(conversion);
        string home = baseUrl + "/";
        Dictionary<string, object?> organization = new()
        {
            ["@type"] = "Organization",
            ["@id"] = home + "#organization",
            ["name"] = string.IsNullOrWhiteSpace(portal.LegalName) ? portal.BrandName : portal.LegalName,
            ["url"] = home,
            ["logo"] = baseUrl + "/img/icon-512.png",
        };
        if (HasRealAddress(portal.SupportEmail))
        {
            organization["email"] = portal.SupportEmail;
        }

        Dictionary<string, object?> website = new()
        {
            ["@type"] = "WebSite",
            ["@id"] = home + "#website",
            ["url"] = home,
            ["name"] = portal.BrandName,
            ["publisher"] = new Dictionary<string, object?> { ["@id"] = home + "#organization" },
        };
        if (SiteDomain(baseUrl, portal.BrandName) is string domain)
        {
            website["alternateName"] = domain;   // search engines may show either as the site's name
        }

        return new Dictionary<string, object?>
        {
            ["@context"] = Context,
            ["@graph"] = new object[]
            {
                website,
                organization,
                new Dictionary<string, object?>
                {
                    ["@type"] = "WebApplication",
                    ["@id"] = home + "#app",
                    ["name"] = portal.BrandName,
                    ["url"] = home,
                    ["description"] = description,
                    ["applicationCategory"] = "DeveloperApplication",
                    ["operatingSystem"] = "Any (runs in a web browser)",
                    ["image"] = baseUrl + "/img/og-card.png",
                    ["publisher"] = new Dictionary<string, object?> { ["@id"] = home + "#organization" },
                    ["offers"] = Offers(pricing, conversion.Bar),
                },
            },
        };
    }

    /// <summary>The default offer, then one per country price (for example India, in rupees).</summary>
    private static object[] Offers(PricingOptions pricing, string bar)
    {
        List<object> offers = [Offer(pricing.Default, null, bar)];
        offers.AddRange(pricing.Countries.Select(c => Offer(new Price(c.Value.AmountMinorUnits, c.Value.Currency), c.Key, bar)));
        return [.. offers];
    }

    private static Dictionary<string, object?> Offer(Price price, string? country, string bar)
    {
        Dictionary<string, object?> offer = new()
        {
            ["@type"] = "Offer",
            ["price"] = (price.AmountMinorUnits / 100m).ToString("0.00", CultureInfo.InvariantCulture),
            ["priceCurrency"] = price.Currency,
            ["description"] = $"Per mock-up, charged when the measured fidelity is at least {bar}, or when you choose to buy a page below it as it is",
        };
        if (country is not null)
        {
            offer["eligibleRegion"] = new Dictionary<string, object?> { ["@type"] = "Country", ["name"] = country };
        }

        return offer;
    }

    /// <summary>The FAQ page's questions and answers.</summary>
    public static object FaqPage(IEnumerable<FaqEntry> entries) => new Dictionary<string, object?>
    {
        ["@context"] = Context,
        ["@type"] = "FAQPage",
        ["mainEntity"] = entries.Select(e => new Dictionary<string, object?>
        {
            ["@type"] = "Question",
            ["name"] = e.Question,
            ["acceptedAnswer"] = new Dictionary<string, object?>
            {
                ["@type"] = "Answer",
                ["text"] = string.Join("\n\n", e.Answer),
            },
        }).ToArray(),
    };

    /// <summary>A breadcrumb trail Home › <paramref name="name"/> for a page below the landing page.</summary>
    public static object Breadcrumb(string baseUrl, string brand, string name, string path) => new Dictionary<string, object?>
    {
        ["@context"] = Context,
        ["@type"] = "BreadcrumbList",
        ["itemListElement"] = new object[]
        {
            new Dictionary<string, object?> { ["@type"] = "ListItem", ["position"] = 1, ["name"] = brand, ["item"] = baseUrl + "/" },
            new Dictionary<string, object?> { ["@type"] = "ListItem", ["position"] = 2, ["name"] = name, ["item"] = baseUrl + path },
        },
    };

    /// <summary>
    /// The bare domain (for example <c>somockup.com</c>), which search engines may show as the site's name; null when it
    /// is only a different spelling of <paramref name="brand"/>.
    /// </summary>
    private static string? SiteDomain(string baseUrl, string brand)
    {
        string host = new Uri(baseUrl).Host;
        host = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        return string.Equals(host, brand, StringComparison.OrdinalIgnoreCase) ? null : host;
    }

    /// <summary>A placeholder support address (example.com) is not published.</summary>
    private static bool HasRealAddress(string address) =>
        !string.IsNullOrWhiteSpace(address) && !address.EndsWith("@example.com", StringComparison.OrdinalIgnoreCase);
}
