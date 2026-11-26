using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Uxc.Web.Services;

namespace Uxc.Web.Controllers;

/// <summary>The facts the policy pages quote, taken from the site's settings so they cannot drift from what it does.</summary>
/// <param name="Business">The legal business name (or the brand when none is configured).</param>
/// <param name="Brand">The brand.</param>
/// <param name="SiteUrl">The site's public address.</param>
/// <param name="SupportEmail">The support address.</param>
/// <param name="SupportPhone">The support telephone number, if configured.</param>
/// <param name="PostalAddress">The postal address, if configured.</param>
/// <param name="Pricing">The prices.</param>
/// <param name="RetentionDays">How long results stay on the conversion server.</param>
/// <param name="AttachmentMegabytes">The largest package sent as an attachment.</param>
/// <param name="Updated">When the policies were last changed.</param>
public sealed record PolicyPage(
    string Business, string Brand, string SiteUrl, string SupportEmail, string? SupportPhone, string? PostalAddress,
    PricingOptions Pricing, int RetentionDays, long AttachmentMegabytes, DateOnly Updated);

/// <summary>
/// Terms &amp; Conditions, Privacy Policy, Refund &amp; Cancellation Policy and Delivery Policy: the pages a payment
/// gateway such as Razorpay checks before activating an account. Have them reviewed before relying on them.
/// </summary>
public sealed class PoliciesController(
    IOptions<PortalOptions> portal,
    IOptions<PricingOptions> pricing,
    IOptions<StorageOptions> storage,
    IOptions<EmailOptions> email,
    SiteUrls urls) : Controller
{
    /// <summary>The date shown as "Last updated" on every policy; change it whenever their wording changes.</summary>
    public static readonly DateOnly Updated = new(2026, 11, 26);

    /// <summary>Terms &amp; Conditions.</summary>
    [HttpGet("/terms")]
    public IActionResult Terms() => View(Page());

    /// <summary>Privacy Policy.</summary>
    [HttpGet("/privacy")]
    public IActionResult Privacy() => View(Page());

    /// <summary>Refund &amp; Cancellation Policy.</summary>
    [HttpGet("/refunds")]
    public IActionResult Refunds() => View(Page());

    /// <summary>Shipping &amp; Delivery Policy (the product is digital).</summary>
    [HttpGet("/delivery")]
    public IActionResult Delivery() => View(Page());

    private PolicyPage Page()
    {
        PortalOptions p = portal.Value;
        return new PolicyPage(
            p.BusinessName,
            p.BrandName,
            urls.Base(Request),
            p.SupportEmail,
            string.IsNullOrWhiteSpace(p.SupportPhone) ? null : p.SupportPhone.Trim(),
            string.IsNullOrWhiteSpace(p.PostalAddress) ? null : p.PostalAddress.Trim(),
            pricing.Value,
            storage.Value.RetentionDays,
            email.Value.EffectiveMaxAttachmentBytes / (1024 * 1024),
            Updated);
    }
}
