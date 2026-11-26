using System.Text;
using System.Text.Json;
using System.Xml;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Uxc.Web.Services;

namespace Uxc.Web.Controllers;

/// <summary><c>robots.txt</c>, <c>sitemap.xml</c> and the web manifest, built from the site's public address and brand.</summary>
public sealed class SeoController(SiteUrls urls, IOptions<PortalOptions> portal) : Controller
{
    /// <summary>The web app manifest (name and icons for bookmarks and home screens).</summary>
    [HttpGet("/site.webmanifest")]
    [ResponseCache(Duration = 86400)]
    public ContentResult Manifest()
    {
        string brand = portal.Value.BrandName;
        string json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["name"] = $"{brand}: mock-up to HTML",
            ["short_name"] = brand,
            ["start_url"] = "/",
            ["display"] = "browser",
            ["background_color"] = "#ffffff",
            ["theme_color"] = "#0d6efd",
            ["icons"] = new[]
            {
                new Dictionary<string, string> { ["src"] = "/img/icon-192.png", ["sizes"] = "192x192", ["type"] = "image/png", ["purpose"] = "any maskable" },
                new Dictionary<string, string> { ["src"] = "/img/icon-512.png", ["sizes"] = "512x512", ["type"] = "image/png", ["purpose"] = "any maskable" },
            },
        });
        return Content(json, "application/manifest+json; charset=utf-8");
    }

    /// <summary>
    /// Lets every crawler in, except to the webhook (which only accepts Razorpay's POSTs). Private pages are kept out
    /// of search results by their noindex header instead, which crawlers can only see when they may fetch the page.
    /// </summary>
    [HttpGet("/robots.txt")]
    [ResponseCache(Duration = 3600)]
    public ContentResult Robots()
    {
        StringBuilder text = new();
        text.Append("User-agent: *\n");
        if (!portal.Value.AllowIndexing)
        {
            return Content(text.Append("Disallow: /\n").ToString(), "text/plain; charset=utf-8");   // staging: nothing to index
        }

        text.Append("Disallow: /webhooks/\n");
        text.Append("Allow: /\n\n");
        text.Append("Sitemap: ").Append(urls.Absolute(Request, "/sitemap.xml")).Append('\n');
        return Content(text.ToString(), "text/plain; charset=utf-8");
    }

    /// <summary>The public pages, for search engines.</summary>
    [HttpGet("/sitemap.xml")]
    [ResponseCache(Duration = 3600)]
    public ContentResult Sitemap()
    {
        StringBuilder xml = new();
        using (XmlWriter writer = XmlWriter.Create(xml, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = false }))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("urlset", "http://www.sitemaps.org/schemas/sitemap/0.9");
            foreach (string page in SiteUrls.IndexablePages)
            {
                writer.WriteStartElement("url");
                writer.WriteElementString("loc", urls.Absolute(Request, page));
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        // StringBuilder output declares UTF-16; the response is UTF-8.
        return Content(xml.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"", StringComparison.Ordinal), "application/xml; charset=utf-8");
    }
}
