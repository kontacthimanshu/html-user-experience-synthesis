using System.Text.Json;
using Microsoft.Extensions.Options;
using Uxc.Web.Models;

namespace Uxc.Web.Services;

/// <summary>What the browser needs to open Razorpay Checkout for a job.</summary>
/// <param name="KeyId">The public key id.</param>
/// <param name="OrderId">The order to pay.</param>
/// <param name="Amount">The amount in the currency's smallest unit.</param>
/// <param name="Currency">The currency.</param>
public sealed record CheckoutOrder(string KeyId, string OrderId, int Amount, string Currency);

/// <summary>
/// Takes payment for conversions that met the guarantee (<see cref="JobState.AwaitingPayment"/>), and for a conversion below
/// it only when the customer chooses to buy it as it is (<see cref="CanBuyAsIs"/>, confirmed with the order and recorded in
/// <see cref="ConversionJob.AcceptedBelowGuaranteeAt"/>). The amount and currency come from configuration (never from the browser).
/// A payment counts once its Checkout signature verifies and Razorpay itself reports it captured for that order, amount
/// and currency; the webhook (<c>payment.captured</c> / <c>order.paid</c>) covers customers who close the browser first.
/// Marking a job paid is idempotent, so the browser and the webhook may both report the same payment.
/// </summary>
public sealed class PaymentService(
    JobStore store,
    IRazorpayGateway gateway,
    DeliveryQueue delivery,
    IOptions<RazorpayOptions> razorpay,
    IOptions<PricingOptions> pricing,
    ILogger<PaymentService> log)
{
    /// <summary>
    /// True when <paramref name="job"/> fell short of the guarantee but produced a measured page, so the customer may
    /// choose to buy it as it is.
    /// </summary>
    public bool CanBuyAsIs(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.State == JobState.FidelityNotMet && job.VisualSimilarity is not null
            && File.Exists(Path.Combine(store.OutputDirectory(job.Id), "index.html"));
    }

    // A job whose payment may be taken: one that met the guarantee, or one below it whose customer confirmed buying it as it is.
    private static bool Payable(ConversionJob j) =>
        j.State == JobState.AwaitingPayment || (j.State == JobState.FidelityNotMet && j.AcceptedBelowGuaranteeAt is not null);

    /// <summary>
    /// The job's order, created on first use; null when the job cannot be paid for. A job below the guarantee needs
    /// <paramref name="acceptBelowGuarantee"/>: the customer's confirmation that they buy it as it is.
    /// </summary>
    public async Task<CheckoutOrder?> GetOrCreateOrderAsync(string jobId, bool acceptBelowGuarantee, CancellationToken cancellation)
    {
        RazorpayOptions o = razorpay.Value;
        ConversionJob? job = await store.GetAsync(jobId, cancellation).ConfigureAwait(false);
        if (job is null || !o.Configured || !(job.State == JobState.AwaitingPayment || (acceptBelowGuarantee && CanBuyAsIs(job))))
        {
            return null;
        }

        if (job.OrderId is string existing)
        {
            return new CheckoutOrder(o.KeyId, existing, job.AmountMinorUnits!.Value, job.Currency!);
        }

        Price price = pricing.Value.For(job.Customer?.Country, asIs: job.State == JobState.FidelityNotMet);   // ₹ for India, USD elsewhere; less as it is
        RazorpayOrder order = await gateway.CreateOrderAsync(price.AmountMinorUnits, price.Currency, receipt: "job_" + job.Id[..24],
            Notes(job), cancellation).ConfigureAwait(false);
        await store.MapOrderAsync(order.Id, job.Id, cancellation).ConfigureAwait(false);

        (ConversionJob? updated, _) = await store.UpdateAsync(job.Id, j =>
        {
            if (j.State is not (JobState.AwaitingPayment or JobState.FidelityNotMet) || j.OrderId is not null)
            {
                return false;   // another request created the order first, or the job moved on: keep what is stored
            }

            if (j.State == JobState.FidelityNotMet)
            {
                j.AcceptedBelowGuaranteeAt = DateTimeOffset.UtcNow;
            }

            j.OrderId = order.Id;
            j.AmountMinorUnits = order.Amount;
            j.Currency = order.Currency;
            return true;
        }, cancellation).ConfigureAwait(false);

        return updated is { OrderId: string id } && Payable(updated)
            ? new CheckoutOrder(o.KeyId, id, updated.AmountMinorUnits!.Value, updated.Currency!)
            : null;
    }

    /// <summary>The order's notes (shown in the Razorpay dashboard): the job and who is buying. At most 15 notes of 256 characters.</summary>
    internal static Dictionary<string, string> Notes(ConversionJob job)
    {
        Dictionary<string, string> notes = new(StringComparer.Ordinal) { ["job_id"] = job.Id, ["email"] = job.Email };
        if (job.Customer is CustomerDetails c)
        {
            void Add(string key, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    notes[key] = value.Length <= 256 ? value : value[..256];
                }
            }

            Add("name", c.Name);
            Add("company", c.Company);
            Add("address", string.Join(", ", c.AddressLines()));
            Add("country", c.Country);
        }

        return notes;
    }

    /// <summary>Confirms a payment reported by Checkout in the browser. True when the job is (now) paid.</summary>
    public async Task<bool> ConfirmAsync(string jobId, string? orderId, string? paymentId, string? signature, CancellationToken cancellation)
    {
        ConversionJob? job = await store.GetAsync(jobId, cancellation).ConfigureAwait(false);
        if (job is null || orderId is null || paymentId is null || job.OrderId != orderId)
        {
            return false;
        }

        if (job.IsPaid)
        {
            return true;
        }

        if (!RazorpaySignature.VerifyPayment(orderId, paymentId, signature, razorpay.Value.KeySecret))
        {
            log.LogWarning("Payment signature mismatch for job {Job}", jobId);
            return false;
        }

        RazorpayPayment payment = await gateway.GetPaymentAsync(paymentId, cancellation).ConfigureAwait(false);
        if (payment.Status == "authorized")
        {
            payment = await gateway.CaptureAsync(paymentId, job.AmountMinorUnits!.Value, job.Currency!, cancellation).ConfigureAwait(false);
        }

        return await MarkPaidAsync(job, payment, cancellation).ConfigureAwait(false);
    }

    /// <summary>Handles a Razorpay webhook whose signature has been verified. True when it was understood.</summary>
    public async Task<bool> HandleWebhookAsync(string body, CancellationToken cancellation)
    {
        RazorpayPayment? payment;
        string? eventName;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            eventName = doc.RootElement.TryGetProperty("event", out JsonElement e) ? e.GetString() : null;
            payment = doc.RootElement.TryGetProperty("payload", out JsonElement payload)
                && payload.TryGetProperty("payment", out JsonElement p)
                && p.TryGetProperty("entity", out JsonElement entity)
                    ? entity.Deserialize<RazorpayPayment>()
                    : null;
        }
        catch (JsonException)
        {
            return false;
        }

        if (eventName is not ("payment.captured" or "order.paid") || payment?.OrderId is null)
        {
            return true;   // an event the portal does not act on
        }

        string? jobId = await store.FindJobByOrderAsync(payment.OrderId, cancellation).ConfigureAwait(false);
        ConversionJob? job = jobId is null ? null : await store.GetAsync(jobId, cancellation).ConfigureAwait(false);
        if (job is null)
        {
            log.LogWarning("Webhook {Event} for unknown order {Order}", eventName, payment.OrderId);
            return true;
        }

        await MarkPaidAsync(job, payment, cancellation).ConfigureAwait(false);
        return true;
    }

    /// <summary>Development only: marks an awaiting job (or, with <paramref name="acceptBelowGuarantee"/>, one below the guarantee) paid without a gateway.</summary>
    public async Task<bool> SimulateAsync(string jobId, bool acceptBelowGuarantee, CancellationToken cancellation)
    {
        if (!razorpay.Value.Simulated)
        {
            return false;
        }

        ConversionJob? current = await store.GetAsync(jobId, cancellation).ConfigureAwait(false);
        bool asIs = current is not null && acceptBelowGuarantee && CanBuyAsIs(current);
        Price price = pricing.Value.Default;
        (ConversionJob? job, _) = await store.UpdateAsync(jobId, j =>
        {
            if (!(j.State == JobState.AwaitingPayment || (asIs && j.State == JobState.FidelityNotMet)))
            {
                return false;
            }

            if (j.State == JobState.FidelityNotMet)
            {
                j.AcceptedBelowGuaranteeAt = DateTimeOffset.UtcNow;
            }

            price = pricing.Value.For(j.Customer?.Country, asIs: j.State == JobState.FidelityNotMet);
            j.OrderId = "order_simulated";
            j.AmountMinorUnits = price.AmountMinorUnits;
            j.Currency = price.Currency;
            return true;
        }, cancellation).ConfigureAwait(false);
        return job is not null && await MarkPaidAsync(job, new RazorpayPayment("pay_simulated", "order_simulated", price.AmountMinorUnits, price.Currency, "captured"), cancellation).ConfigureAwait(false);
    }

    private async Task<bool> MarkPaidAsync(ConversionJob job, RazorpayPayment payment, CancellationToken cancellation)
    {
        if (payment.Status != "captured" || payment.OrderId != job.OrderId || payment.Amount != job.AmountMinorUnits
            || !string.Equals(payment.Currency, job.Currency, StringComparison.OrdinalIgnoreCase))
        {
            log.LogWarning("Payment {Payment} does not pay job {Job}: status {Status}, order {Order}, {Amount} {Currency}",
                payment.Id, job.Id, payment.Status, payment.OrderId, payment.Amount, payment.Currency);
            return false;
        }

        (ConversionJob? updated, bool changed) = await store.UpdateAsync(job.Id, j =>
        {
            if (!Payable(j) || j.OrderId != payment.OrderId)
            {
                return false;
            }

            j.BoughtBelowGuarantee = j.State == JobState.FidelityNotMet;
            j.State = JobState.Paid;
            j.PaymentId = payment.Id;
            j.PaidAt = DateTimeOffset.UtcNow;
            return true;
        }, cancellation).ConfigureAwait(false);

        if (changed)
        {
            log.LogInformation("Job {Job} paid by {Payment}", job.Id, payment.Id);
            delivery.Enqueue(job.Id);
        }

        return updated?.IsPaid == true;
    }
}
