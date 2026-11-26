using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Uxc.Web.Services;

/// <summary>
/// Razorpay signature checks (HMAC-SHA256, hex). Checkout signs <c>order_id|payment_id</c> with the key secret; webhooks
/// sign the raw request body with the webhook secret. Comparisons are constant-time.
/// </summary>
public static class RazorpaySignature
{
    /// <summary>The signature Razorpay sends with <paramref name="payload"/> signed by <paramref name="secret"/>.</summary>
    public static string Compute(string payload, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload)));

    /// <summary>True when <paramref name="signature"/> is Checkout's signature of the order and payment.</summary>
    public static bool VerifyPayment(string orderId, string paymentId, string? signature, string keySecret) =>
        Matches(Compute($"{orderId}|{paymentId}", keySecret), signature);

    /// <summary>True when <paramref name="signature"/> (header X-Razorpay-Signature) signs <paramref name="body"/>.</summary>
    public static bool VerifyWebhook(string body, string? signature, string webhookSecret) =>
        !string.IsNullOrEmpty(webhookSecret) && Matches(Compute(body, webhookSecret), signature);

    private static bool Matches(string expected, string? actual)
    {
        if (string.IsNullOrEmpty(actual) || actual.Length != expected.Length)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(actual.ToLowerInvariant()));
    }
}

/// <summary>A Razorpay order.</summary>
public sealed record RazorpayOrder(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("amount")] int Amount,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("status")] string Status);

/// <summary>A Razorpay payment.</summary>
public sealed record RazorpayPayment(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("order_id")] string? OrderId,
    [property: JsonPropertyName("amount")] int Amount,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("status")] string Status);

/// <summary>The part of the Razorpay API the portal uses.</summary>
public interface IRazorpayGateway
{
    /// <summary>Creates an order for <paramref name="amount"/> (smallest currency unit) in <paramref name="currency"/>.</summary>
    Task<RazorpayOrder> CreateOrderAsync(int amount, string currency, string receipt, IReadOnlyDictionary<string, string> notes, CancellationToken cancellation);

    /// <summary>Fetches a payment.</summary>
    Task<RazorpayPayment> GetPaymentAsync(string paymentId, CancellationToken cancellation);

    /// <summary>Captures an authorized payment.</summary>
    Task<RazorpayPayment> CaptureAsync(string paymentId, int amount, string currency, CancellationToken cancellation);
}

/// <summary>The Razorpay REST API (basic authentication with the key id and secret; no SDK needed).</summary>
public sealed class RazorpayGateway : IRazorpayGateway
{
    private readonly HttpClient _http;

    /// <summary>Creates the gateway on <paramref name="http"/>, configured from <paramref name="options"/>.</summary>
    public RazorpayGateway(HttpClient http, IOptions<RazorpayOptions> options)
    {
        ArgumentNullException.ThrowIfNull(http);
        RazorpayOptions o = options.Value;
        _http = http;
        _http.BaseAddress = new Uri(o.ApiBaseUrl);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{o.KeyId}:{o.KeySecret}")));
    }

    /// <inheritdoc />
    public async Task<RazorpayOrder> CreateOrderAsync(int amount, string currency, string receipt, IReadOnlyDictionary<string, string> notes, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync("v1/orders", new
        {
            amount,
            currency,
            receipt,
            notes,
        }, cancellation).ConfigureAwait(false);
        return await Read<RazorpayOrder>(response, cancellation).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RazorpayPayment> GetPaymentAsync(string paymentId, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await _http.GetAsync(new Uri($"v1/payments/{Uri.EscapeDataString(paymentId)}", UriKind.Relative), cancellation).ConfigureAwait(false);
        return await Read<RazorpayPayment>(response, cancellation).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RazorpayPayment> CaptureAsync(string paymentId, int amount, string currency, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync($"v1/payments/{Uri.EscapeDataString(paymentId)}/capture", new { amount, currency }, cancellation).ConfigureAwait(false);
        return await Read<RazorpayPayment>(response, cancellation).ConfigureAwait(false);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response, CancellationToken cancellation)
    {
        string body = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Razorpay returned {(int)response.StatusCode}: {body}", null, response.StatusCode);
        }

        return JsonSerializer.Deserialize<T>(body) ?? throw new HttpRequestException("Razorpay returned an empty response.");
    }
}
