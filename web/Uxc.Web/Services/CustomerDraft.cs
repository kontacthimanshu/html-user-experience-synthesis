using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Uxc.Web.Models;

namespace Uxc.Web.Services;

/// <summary>
/// Carries the customer's details from step 1 of the wizard to step 2 (the upload), and pre-fills step 1 when the
/// customer goes back or converts another mock-up. The details travel in a cookie that is encrypted and signed with
/// ASP.NET Data Protection and expires after <see cref="Lifetime"/>, so it can be neither read nor forged in the browser.
/// </summary>
public sealed class CustomerDraft(IDataProtectionProvider protection, TimeProvider clock)
{
    /// <summary>The cookie's name.</summary>
    public const string CookieName = "uxc-customer";

    /// <summary>How long the details are remembered.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(4);

    private readonly ITimeLimitedDataProtector _protector = protection.CreateProtector("Uxc.Web.CustomerDraft.v1").ToTimeLimitedDataProtector();

    /// <summary>Remembers <paramref name="customer"/> for this browser.</summary>
    public void Save(HttpContext context, CustomerDetails customer)
    {
        ArgumentNullException.ThrowIfNull(context);
        string value = _protector.Protect(JsonSerializer.Serialize(customer), clock.GetUtcNow() + Lifetime);
        context.Response.Cookies.Append(CookieName, value, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            IsEssential = true,   // needed to complete the purchase the customer started
            MaxAge = Lifetime,
        });
    }

    /// <summary>The remembered details, or null when there are none (or they expired or were tampered with).</summary>
    public CustomerDetails? Read(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Request.Cookies.TryGetValue(CookieName, out string? value) || string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<CustomerDetails>(_protector.Unprotect(value));
        }
        catch (Exception e) when (e is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>How long a conversion is expected to take (for the progress bar; uxc does not report its own progress).</summary>
public static class ConversionEstimate
{
    /// <summary>
    /// The expected seconds for a <paramref name="width"/> × <paramref name="height"/> mock-up, from runs on the goldens:
    /// 1280 × 800 took 7–9 s; 1920 × 1080 up to about 45 s when several correction rounds run. The bar eases towards
    /// 95%, so an estimate on the short side reads better than one that leaves the bar idling at 20% until the end.
    /// </summary>
    public static int Seconds(int width, int height)
    {
        double megapixels = (double)width * height / 1_000_000;
        return (int)Math.Clamp(4 + (megapixels * 12), 10, 600);
    }
}
