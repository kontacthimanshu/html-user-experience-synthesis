using System.ComponentModel.DataAnnotations;
using Uxc.Web.Services;

namespace Uxc.Web.Models;

/// <summary>
/// The customer, taken in step 1 of the wizard: who is buying, where the HTML is sent, and the billing address. It is
/// stored with the job and written to the archive (<c>customer.json</c> in the job's <c>successful</c> or <c>failures</c> folder).
/// </summary>
public sealed class CustomerDetails
{
    /// <summary>The customer's full name.</summary>
    [Required(ErrorMessage = "Enter your name.")]
    [StringLength(100, ErrorMessage = "The name is too long.")]
    [Display(Name = "Full name")]
    public string? Name { get; set; }

    /// <summary>Where the deliverable is sent.</summary>
    [Required(ErrorMessage = "Enter the email address the HTML should be sent to.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(254, ErrorMessage = "The email address is too long.")]
    [Display(Name = "Email address")]
    public string? Email { get; set; }

    /// <summary>The company, when buying for one.</summary>
    [StringLength(120, ErrorMessage = "The company name is too long.")]
    [Display(Name = "Company (optional)")]
    public string? Company { get; set; }

    /// <summary>The first address line.</summary>
    [Required(ErrorMessage = "Enter your street address.")]
    [StringLength(120)]
    [Display(Name = "Address")]
    public string? AddressLine1 { get; set; }

    /// <summary>The second address line.</summary>
    [StringLength(120)]
    [Display(Name = "Address line 2 (optional)")]
    public string? AddressLine2 { get; set; }

    /// <summary>The city or town.</summary>
    [Required(ErrorMessage = "Enter your city.")]
    [StringLength(80)]
    [Display(Name = "City")]
    public string? City { get; set; }

    /// <summary>The state, province or region.</summary>
    [StringLength(80)]
    [Display(Name = "State / province (optional)")]
    public string? State { get; set; }

    /// <summary>The postal or ZIP code.</summary>
    [Required(ErrorMessage = "Enter your postal code.")]
    [StringLength(20)]
    [Display(Name = "Postal / ZIP code")]
    public string? PostalCode { get; set; }

    /// <summary>The country.</summary>
    [Required(ErrorMessage = "Enter your country.")]
    [StringLength(60)]
    [Display(Name = "Country")]
    public string? Country { get; set; }

    /// <summary>A copy with every value trimmed and blanks as null.</summary>
    public CustomerDetails Normalized() => new()
    {
        Name = Clean(Name),
        Email = Clean(Email),
        Company = Clean(Company),
        AddressLine1 = Clean(AddressLine1),
        AddressLine2 = Clean(AddressLine2),
        City = Clean(City),
        State = Clean(State),
        PostalCode = Clean(PostalCode),
        Country = Clean(Country),
    };

    /// <summary>The address on separate lines (no name or company).</summary>
    public IEnumerable<string> AddressLines()
    {
        foreach (string? line in (string?[])[AddressLine1, AddressLine2, string.Join(" ", new[] { City, State, PostalCode }.Where(s => !string.IsNullOrWhiteSpace(s))), Country])
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                yield return line;
            }
        }
    }

    private static string? Clean(string? value)
    {
        string? v = value?.Trim();
        return string.IsNullOrEmpty(v) ? null : new string([.. v.Where(c => !char.IsControl(c))]);
    }
}

/// <summary>Step 2 of the wizard: the mock-up.</summary>
public sealed class UploadForm
{
    /// <summary>The mock-up.</summary>
    [Display(Name = "Your mock-up (PNG or JPEG)")]
    public IFormFile? Mockup { get; set; }

    /// <summary>The customer agreed to the terms (the guarantee and how the result is measured).</summary>
    [Range(typeof(bool), "true", "true", ErrorMessage = "Please accept the terms to continue.")]
    public bool AcceptTerms { get; set; }
}

/// <summary>The Contact Us form.</summary>
public sealed class ContactForm
{
    /// <summary>The sender's name.</summary>
    [Required(ErrorMessage = "Enter your name.")]
    [StringLength(100)]
    public string? Name { get; set; }

    /// <summary>The sender's email address.</summary>
    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(254)]
    public string? Email { get; set; }

    /// <summary>An optional conversion reference.</summary>
    [StringLength(64)]
    [Display(Name = "Order or job reference (optional)")]
    public string? Reference { get; set; }

    /// <summary>The message.</summary>
    [Required(ErrorMessage = "Enter a message.")]
    [StringLength(4000, MinimumLength = 10, ErrorMessage = "The message must be between 10 and 4000 characters.")]
    public string? Message { get; set; }

    /// <summary>A field hidden from people; bots fill it in (spam trap).</summary>
    public string? Website { get; set; }
}

/// <summary>The job page.</summary>
/// <param name="Job">The job.</param>
/// <param name="Price">The price as shown, for example <c>USD 5</c>.</param>
/// <param name="PaymentsAvailable">Real payments can be taken.</param>
/// <param name="PaymentsSimulated">Payments are simulated (Development only).</param>
/// <param name="QueuePosition">How many jobs are waiting, when the job is queued.</param>
/// <param name="EstimatedSeconds">The estimated conversion time, for the progress bar.</param>
/// <param name="CanBuyAsIs">The conversion fell short of the guarantee but may be bought as it is.</param>
/// <param name="Fixes">The manual fixes still needed, for a conversion bought below the guarantee.</param>
public sealed record JobPage(ConversionJob Job, Price Price, bool PaymentsAvailable, bool PaymentsSimulated, int QueuePosition, int EstimatedSeconds = 0,
    bool CanBuyAsIs = false, IReadOnlyList<ManualFix>? Fixes = null);

/// <summary>Step 2 of the wizard: the upload form and the customer it is for.</summary>
/// <param name="Form">The upload form.</param>
/// <param name="Customer">The details from step 1.</param>
public sealed record UploadPage(UploadForm Form, CustomerDetails Customer);
