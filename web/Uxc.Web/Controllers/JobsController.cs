using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Uxc.Web.Models;
using Uxc.Web.Services;

namespace Uxc.Web.Controllers;

/// <summary>
/// One conversion: its progress, its verdict (with reasons when the guarantee was not met), payment, and the download
/// once paid. The job id in the address is the customer's access key (128 random bits).
/// </summary>
[Route("jobs/{id}")]
[EnableRateLimiting(RateLimits.Pages)]
public sealed class JobsController(
    JobStore store,
    ConversionQueue queue,
    PaymentService payments,
    DeliveryService delivery,
    IOptions<RazorpayOptions> razorpay,
    IOptions<PricingOptions> pricing,
    ILogger<JobsController> log) : Controller
{
    /// <summary>The job page.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Show(string id, CancellationToken cancellation)
    {
        ConversionJob? job = await store.GetAsync(id, cancellation).ConfigureAwait(false);
        if (job is null)
        {
            return NotFound();
        }

        return View(Page(job));
    }

    /// <summary>
    /// Step 4: the payment page (order summary and the Razorpay button), for a conversion that met the guarantee or one
    /// below it that the customer may buy as it is.
    /// </summary>
    [HttpGet("pay")]
    public async Task<IActionResult> Pay(string id, CancellationToken cancellation)
    {
        ConversionJob? job = await store.GetAsync(id, cancellation).ConfigureAwait(false);
        if (job is null)
        {
            return NotFound();
        }

        return job.State == JobState.AwaitingPayment || payments.CanBuyAsIs(job) ? View(Page(job)) : RedirectToAction(nameof(Show), new { id });
    }

    /// <summary>The job's state, for the page to poll while it converts.</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(string id, CancellationToken cancellation)
    {
        ConversionJob? job = await store.GetAsync(id, cancellation).ConfigureAwait(false);
        if (job is null)
        {
            return NotFound();
        }

        double elapsed = job.StartedAt is DateTimeOffset started ? Math.Max(0, (DateTimeOffset.UtcNow - started).TotalSeconds) : 0;
        return Json(new
        {
            state = job.State.ToString(),
            updatedAt = job.UpdatedAt,
            queueAhead = job.State == JobState.Queued ? queue.Count : 0,
            elapsedSeconds = Math.Round(elapsed),
            estimatedSeconds = ConversionEstimate.Seconds(job.Width, job.Height),
        });
    }

    private JobPage Page(ConversionJob job)
    {
        RazorpayOptions o = razorpay.Value;
        // An order fixes the amount; before one exists, the customer's billing country decides (₹ for India).
        Price price = job.AmountMinorUnits is int amount && job.Currency is string currency
            ? new Price(amount, currency)
            : pricing.Value.For(job.Customer?.Country, asIs: payments.CanBuyAsIs(job));
        return new JobPage(job, price, o.Configured && !o.Simulated, o.Simulated,
            job.State == JobState.Queued ? queue.Count : 0, ConversionEstimate.Seconds(job.Width, job.Height),
            CanBuyAsIs: payments.CanBuyAsIs(job),
            Fixes: job.IsPaid && job.BoughtBelowGuarantee ? delivery.Fixes(job) : null);
    }

    /// <summary>The browser's screenshot of the generated page (a picture, not the HTML).</summary>
    [HttpGet("preview")]
    public async Task<IActionResult> Preview(string id, CancellationToken cancellation)
    {
        ConversionJob? job = await store.GetAsync(id, cancellation).ConfigureAwait(false);
        string? path = job is null ? null : FidelityAssessor.PreviewPath(store.OutputDirectory(job.Id));
        return path is not null && job!.HasPreview && System.IO.File.Exists(path) ? PhysicalFile(path, "image/png") : NotFound();
    }

    /// <summary>The uploaded mock-up.</summary>
    [HttpGet("mockup")]
    public async Task<IActionResult> Mockup(string id, CancellationToken cancellation)
    {
        ConversionJob? job = await store.GetAsync(id, cancellation).ConfigureAwait(false);
        if (job is null || !System.IO.File.Exists(store.InputPath(job)))
        {
            return NotFound();
        }

        return PhysicalFile(store.InputPath(job), job.InputFileName.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg");
    }

    /// <summary>
    /// Creates (or returns) the Razorpay order for a job that met the guarantee, or for one below it when the customer
    /// confirmed buying it as it is (<paramref name="acceptBelowGuarantee"/>).
    /// </summary>
    [HttpPost("order")]
    public async Task<IActionResult> Order(string id, [FromForm(Name = "acceptBelowGuarantee")] bool acceptBelowGuarantee, CancellationToken cancellation)
    {
        try
        {
            if (!acceptBelowGuarantee && await store.GetAsync(id, cancellation).ConfigureAwait(false) is ConversionJob job && payments.CanBuyAsIs(job))
            {
                return BadRequest(new { error = "Please tick the box to confirm that you are buying this page as it is, below the guarantee." });
            }

            CheckoutOrder? order = await payments.GetOrCreateOrderAsync(id, acceptBelowGuarantee, cancellation).ConfigureAwait(false);
            return order is null
                ? Conflict(new { error = "This conversion cannot be paid for." })
                : Json(new { keyId = order.KeyId, orderId = order.OrderId, amount = order.Amount, currency = order.Currency });
        }
        catch (HttpRequestException e)
        {
            log.LogError(e, "Could not create a Razorpay order for job {Job}", id);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The payment gateway is not responding. Please try again in a moment." });
        }
    }

    /// <summary>Confirms a payment that Razorpay Checkout reported in the browser.</summary>
    [HttpPost("payment")]
    public async Task<IActionResult> Payment(string id, [FromForm(Name = "razorpay_order_id")] string? orderId,
        [FromForm(Name = "razorpay_payment_id")] string? paymentId, [FromForm(Name = "razorpay_signature")] string? signature, CancellationToken cancellation)
    {
        try
        {
            bool paid = await payments.ConfirmAsync(id, orderId, paymentId, signature, cancellation).ConfigureAwait(false);
            return paid ? Json(new { paid = true }) : BadRequest(new { error = "The payment could not be verified. If you were charged, it will be confirmed automatically within a few minutes, or contact us." });
        }
        catch (HttpRequestException e)
        {
            log.LogError(e, "Could not verify payment {Payment} for job {Job}", paymentId, id);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "We could not reach the payment gateway to confirm your payment. It will be confirmed automatically within a few minutes." });
        }
    }

    /// <summary>Development only: pays without a gateway.</summary>
    [HttpPost("simulate-payment")]
    public async Task<IActionResult> SimulatePayment(string id, [FromForm(Name = "acceptBelowGuarantee")] bool acceptBelowGuarantee, CancellationToken cancellation) =>
        await payments.SimulateAsync(id, acceptBelowGuarantee, cancellation).ConfigureAwait(false) ? RedirectToAction(nameof(Show), new { id }) : NotFound();

    /// <summary>The deliverable, once paid.</summary>
    [HttpGet("download")]
    public async Task<IActionResult> Download(string id, CancellationToken cancellation)
    {
        ConversionJob? job = await store.GetAsync(id, cancellation).ConfigureAwait(false);
        if (job is null || !job.IsPaid)
        {
            return NotFound();
        }

        return PhysicalFile(delivery.EnsurePackage(job), "application/zip", DeliveryService.DeliverableName(job));
    }
}
