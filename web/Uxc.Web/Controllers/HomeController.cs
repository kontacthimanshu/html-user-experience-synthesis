using System.Diagnostics;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Uxc.Web.Models;
using Uxc.Web.Services;

namespace Uxc.Web.Controllers;

/// <summary>
/// The purchase wizard (step 1 your details on the landing page, step 2 upload and convert), About and Contact Us.
/// Steps 3 (result) and 4 (payment) are in <see cref="JobsController"/>.
/// </summary>
public sealed class HomeController(
    JobStore store,
    UploadValidator validator,
    ConversionQueue queue,
    CustomerDraft draft,
    IEmailSender email,
    IOptions<PortalOptions> portal,
    ILogger<HomeController> log) : Controller
{
    /// <summary>The landing page with step 1, the customer's details (pre-filled when remembered).</summary>
    [HttpGet("/")]
    public IActionResult Index() => View(draft.Read(HttpContext) ?? new CustomerDetails());

    /// <summary>Step 1: checks and remembers the customer's details, then moves on to the upload.</summary>
    [HttpPost("/")]
    public IActionResult Index(CustomerDetails customer)
    {
        ArgumentNullException.ThrowIfNull(customer);
        if (customer.Email is string address && !IsDeliverable(address))
        {
            ModelState.AddModelError(nameof(CustomerDetails.Email), "Enter a valid email address.");
        }

        if (!ModelState.IsValid)
        {
            return View(customer);
        }

        draft.Save(HttpContext, customer.Normalized());
        return RedirectToAction(nameof(Upload));
    }

    /// <summary>Step 2: the file dialog and the Convert button (step 1 must be done first).</summary>
    [HttpGet("/upload")]
    public IActionResult Upload()
    {
        CustomerDetails? customer = draft.Read(HttpContext);
        return customer is null ? RedirectToAction(nameof(Index)) : View(new UploadPage(new UploadForm(), customer));
    }

    /// <summary>
    /// Step 2: accepts one mock-up for the remembered customer and queues the conversion. The page's script posts it
    /// with a progress bar and asks for JSON (<c>{ redirect }</c> or <c>{ errors }</c>); without script it is a normal form post.
    /// </summary>
    [HttpPost("/upload")]
    [EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(RateLimits.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RateLimits.MaxRequestBytes)]
    public async Task<IActionResult> Upload(UploadForm form, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(form);
        bool json = Request.Headers.Accept.Any(a => a?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);
        CustomerDetails? customer = draft.Read(HttpContext);
        if (customer is null || !TryValidateModel(customer, nameof(UploadPage.Customer)))
        {
            ModelState.Clear();   // the details expired (or were never given): start again at step 1
            return json ? Json(new { redirect = Url.Action(nameof(Index)) }) : RedirectToAction(nameof(Index));
        }

        ModelState.Clear();   // the customer's own entries were validated above, under a prefix
        TryValidateModel(form);
        if (Request.Form.Files.Count > 1)
        {
            ModelState.AddModelError(nameof(UploadForm.Mockup), "Upload one mock-up at a time.");
        }

        if (form.Mockup is null || form.Mockup.Length == 0)
        {
            ModelState.AddModelError(nameof(UploadForm.Mockup), "Choose a PNG or JPEG mock-up to convert.");
        }

        ImageCheck? image = null;
        if (ModelState.IsValid)
        {
            using Stream peek = form.Mockup!.OpenReadStream();
            UploadCheck check = validator.Check(form.Mockup.FileName, form.Mockup.Length, peek);
            if (!check.Accepted)
            {
                ModelState.AddModelError(nameof(UploadForm.Mockup), check.Error!);
            }

            image = check.Image;
        }

        if (ModelState.IsValid)
        {
            ConversionJob job;
            await using (Stream content = form.Mockup!.OpenReadStream())
            {
                job = await store.CreateAsync(customer, form.Mockup.FileName, image!, content, cancellation).ConfigureAwait(false);
            }

            if (queue.TryEnqueue(job.Id))
            {
                log.LogInformation("Job {Job} queued ({Width}×{Height})", job.Id, job.Width, job.Height);
                string target = Url.Action(nameof(JobsController.Show), "Jobs", new { id = job.Id })!;
                return json ? Json(new { redirect = target }) : Redirect(target);
            }

            await store.DeleteAsync(job.Id, cancellation).ConfigureAwait(false);
            ModelState.AddModelError(string.Empty, "We are converting a lot of mock-ups right now. Please try again in a few minutes.");
        }

        if (json)
        {
            return BadRequest(new
            {
                errors = ModelState.Where(e => e.Value?.Errors.Count > 0)
                    .ToDictionary(e => e.Key.Length == 0 ? "form" : e.Key, e => e.Value!.Errors.Select(x => x.ErrorMessage).ToArray()),
            });
        }

        return View(new UploadPage(form, customer));
    }

    /// <summary>About the service and the guarantee.</summary>
    [HttpGet("/about")]
    public IActionResult About() => View();

    /// <summary>Worked examples: mock-ups, the pages generated from them and their measured fidelity.</summary>
    [HttpGet("/examples")]
    public IActionResult Examples([FromServices] ExampleCatalog examples)
    {
        ArgumentNullException.ThrowIfNull(examples);
        return View(examples.All);
    }

    /// <summary>Frequently asked questions.</summary>
    [HttpGet("/faq")]
    public IActionResult Faq(
        [FromServices] IOptions<PricingOptions> pricing,
        [FromServices] IOptions<ConversionOptions> conversion,
        [FromServices] IOptions<StorageOptions> storage)
    {
        ArgumentNullException.ThrowIfNull(pricing);
        ArgumentNullException.ThrowIfNull(conversion);
        ArgumentNullException.ThrowIfNull(storage);
        return View(Models.Faq.Entries(pricing.Value, conversion.Value, storage.Value, portal.Value.BrandName));
    }

    /// <summary>The Contact Us form.</summary>
    [HttpGet("/contact")]
    public IActionResult Contact() => View(new ContactForm());

    /// <summary>Stores a Contact Us message and forwards it to support.</summary>
    [HttpPost("/contact")]
    [EnableRateLimiting(RateLimits.Contact)]
    public async Task<IActionResult> Contact(ContactForm form, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (!string.IsNullOrEmpty(form.Website))
        {
            TempData["ContactSent"] = true;   // spam trap: pretend success, keep nothing
            return RedirectToAction(nameof(Contact));
        }

        if (form.Email is string address && !IsDeliverable(address))
        {
            ModelState.AddModelError(nameof(ContactForm.Email), "Enter a valid email address.");
        }

        if (!ModelState.IsValid)
        {
            return View(form);
        }

        string folder = Path.Combine(store.Root, "contact");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, $"{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{JobStore.NewId()[..8]}.json");
        await System.IO.File.WriteAllTextAsync(file, JsonSerializer.Serialize(new
        {
            receivedAt = DateTimeOffset.UtcNow,
            name = form.Name,
            email = form.Email,
            reference = form.Reference,
            message = form.Message,
        }), cancellation).ConfigureAwait(false);

        try
        {
            await email.SendAsync(new EmailMessage(
                portal.Value.SupportEmail,
                $"Contact form: {form.Name}",
                $"From: {form.Name} <{form.Email}>\nReference: {form.Reference}\n\n{form.Message}",
                ReplyTo: form.Email), cancellation).ConfigureAwait(false);
        }
        catch (Exception e) when (e is SmtpException or EmailSendException or InvalidOperationException or IOException)
        {
            log.LogError(e, "Contact message saved to {File} but not emailed", file);
        }

        TempData["ContactSent"] = true;
        return RedirectToAction(nameof(Contact));
    }

    /// <summary>The error page.</summary>
    [Route("/error")]
    [IgnoreAntiforgeryToken]   // re-executed for failed POSTs too (status code pages)
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View(model: Activity.Current?.Id ?? HttpContext.TraceIdentifier);

    /// <summary>True when <paramref name="address"/> is a single plain mailbox (no display name, no list).</summary>
    internal static bool IsDeliverable(string address)
    {
        string a = address.Trim();
        return a.Length is > 3 and <= 254
            && MailAddress.TryCreate(a, out MailAddress? parsed)
            && string.Equals(parsed.Address, a, StringComparison.OrdinalIgnoreCase)
            && parsed.Host.Contains('.', StringComparison.Ordinal)
            && !parsed.Host.StartsWith('.') && !parsed.Host.EndsWith('.');
    }
}
