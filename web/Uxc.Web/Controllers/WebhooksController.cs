using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Uxc.Web.Services;

namespace Uxc.Web.Controllers;

/// <summary>
/// Razorpay webhooks (configure <c>https://&lt;site&gt;/webhooks/razorpay</c> in the dashboard for <c>payment.captured</c>
/// and <c>order.paid</c>, with the secret in <c>Razorpay:WebhookSecret</c>). Requests whose signature does not verify
/// are refused, so nobody can mark a job paid by posting here.
/// </summary>
[ApiController]
[IgnoreAntiforgeryToken]
[Route("webhooks/razorpay")]
public sealed class WebhooksController(PaymentService payments, IOptions<RazorpayOptions> razorpay, ILogger<WebhooksController> log) : ControllerBase
{
    /// <summary>Receives one webhook event.</summary>
    [HttpPost]
    [RequestSizeLimit(256 * 1024)]
    public async Task<IActionResult> Receive(CancellationToken cancellation)
    {
        using StreamReader reader = new(Request.Body, Encoding.UTF8);
        string body = await reader.ReadToEndAsync(cancellation).ConfigureAwait(false);
        string? signature = Request.Headers["X-Razorpay-Signature"];
        if (!RazorpaySignature.VerifyWebhook(body, signature, razorpay.Value.WebhookSecret))
        {
            log.LogWarning("Refused a Razorpay webhook with a bad signature");
            return Unauthorized();
        }

        return await payments.HandleWebhookAsync(body, cancellation).ConfigureAwait(false) ? Ok() : BadRequest();
    }
}
