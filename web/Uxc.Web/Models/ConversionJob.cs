namespace Uxc.Web.Models;

/// <summary>Where a conversion is in its life.</summary>
public enum JobState
{
    /// <summary>Uploaded, waiting for a converter.</summary>
    Queued,

    /// <summary>uxc is running.</summary>
    Converting,

    /// <summary>
    /// Converted, but below the guaranteed fidelity: nothing is charged unless the customer chooses to buy the page as it
    /// is (then the reasons, and the manual fixes, come with it).
    /// </summary>
    FidelityNotMet,

    /// <summary>Converted at or above the guaranteed fidelity; waiting for the customer to pay.</summary>
    AwaitingPayment,

    /// <summary>Paid; the deliverable is being emailed.</summary>
    Paid,

    /// <summary>Paid and emailed.</summary>
    Delivered,

    /// <summary>The conversion could not run or the image was refused: nothing is charged and the reasons are shown.</summary>
    Failed,
}

/// <summary>One reason why the guarantee could not be met, in words a customer understands.</summary>
/// <param name="Title">The short headline.</param>
/// <param name="Detail">The explanation.</param>
public sealed record FidelityReason(string Title, string Detail);

/// <summary>One customer conversion: an uploaded mock-up, its result and its payment.</summary>
public sealed class ConversionJob
{
    /// <summary>The unguessable job id (32 lowercase hex characters); it is also the customer's access key.</summary>
    public required string Id { get; init; }

    /// <summary>Where the deliverable is sent (the customer's email address).</summary>
    public required string Email { get; init; }

    /// <summary>The customer's details from step 1 of the wizard (null only for jobs created before the wizard existed).</summary>
    public CustomerDetails? Customer { get; init; }

    /// <summary>When the converter started on this job (for the progress bar).</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>The uploaded file's name, for display only (never used as a path).</summary>
    public required string OriginalFileName { get; init; }

    /// <summary>The stored input's file name inside the job directory (<c>input.png</c> or <c>input.jpg</c>).</summary>
    public required string InputFileName { get; init; }

    /// <summary>The image's width in pixels.</summary>
    public int Width { get; init; }

    /// <summary>The image's height in pixels.</summary>
    public int Height { get; init; }

    /// <summary>The current state.</summary>
    public JobState State { get; set; } = JobState.Queued;

    /// <summary>When the job was created.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When the job last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The measured visual similarity (0..1), when measured.</summary>
    public double? VisualSimilarity { get; set; }

    /// <summary>The fidelity the conversion had to reach.</summary>
    public double Threshold { get; set; }

    /// <summary>Why the guarantee was not met (FidelityNotMet, Failed).</summary>
    public List<FidelityReason> Reasons { get; set; } = [];

    /// <summary>A screenshot of the generated page exists.</summary>
    public bool HasPreview { get; set; }

    /// <summary>
    /// When the customer confirmed buying this conversion as it is, below the guarantee (set with the order; the payment
    /// counts only for a job whose customer confirmed).
    /// </summary>
    public DateTimeOffset? AcceptedBelowGuaranteeAt { get; set; }

    /// <summary>Paid for although below the guarantee: the delivery lists the manual fixes still needed.</summary>
    public bool BoughtBelowGuarantee { get; set; }

    /// <summary>The Razorpay order created for this job.</summary>
    public string? OrderId { get; set; }

    /// <summary>The Razorpay payment that paid the order.</summary>
    public string? PaymentId { get; set; }

    /// <summary>The amount charged, in the currency's smallest unit.</summary>
    public int? AmountMinorUnits { get; set; }

    /// <summary>The currency charged.</summary>
    public string? Currency { get; set; }

    /// <summary>When the payment was confirmed.</summary>
    public DateTimeOffset? PaidAt { get; set; }

    /// <summary>How many delivery emails were attempted.</summary>
    public int DeliveryAttempts { get; set; }

    /// <summary>When the deliverable was emailed.</summary>
    public DateTimeOffset? DeliveredAt { get; set; }

    /// <summary>The last delivery failure (internal; not shown to customers).</summary>
    public string? DeliveryError { get; set; }

    /// <summary>When the conversion reached its verdict (the archive's date folder is this day, UTC).</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>When the job was written to the archive (the <c>successful</c> or <c>failures</c> container).</summary>
    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary>How many archive uploads were attempted.</summary>
    public int ArchiveAttempts { get; set; }

    /// <summary>The last archive failure (internal; not shown to customers).</summary>
    public string? ArchiveError { get; set; }

    /// <summary>True once the conversion has a verdict (successful, below the guarantee, or failed).</summary>
    public bool IsConverted => State is not (JobState.Queued or JobState.Converting);

    /// <summary>True when the conversion met the guarantee (whether or not it has been paid for yet).</summary>
    public bool MetGuarantee => State == JobState.AwaitingPayment || (IsPaid && !BoughtBelowGuarantee);

    /// <summary>True once paid (the deliverable may be downloaded).</summary>
    public bool IsPaid => State is JobState.Paid or JobState.Delivered;
}
