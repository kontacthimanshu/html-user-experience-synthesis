using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;

namespace Uxc.Web.Services;

/// <summary>One outgoing email.</summary>
/// <param name="To">The recipient.</param>
/// <param name="Subject">The subject.</param>
/// <param name="TextBody">The plain-text body.</param>
/// <param name="HtmlBody">The HTML body (optional).</param>
/// <param name="AttachmentPath">A file to attach (optional).</param>
/// <param name="AttachmentName">The attachment's name.</param>
/// <param name="ReplyTo">The reply-to address (optional).</param>
public sealed record EmailMessage(string To, string Subject, string TextBody, string? HtmlBody = null, string? AttachmentPath = null, string? AttachmentName = null, string? ReplyTo = null);

/// <summary>Sends email.</summary>
public interface IEmailSender
{
    /// <summary>Sends <paramref name="message"/>; throws when it could not be handed to the mail server.</summary>
    Task SendAsync(EmailMessage message, CancellationToken cancellation);
}

/// <summary>
/// Sends email over SMTP, or in <c>PickupDirectory</c> mode writes each message as an .eml file under the storage root
/// (for development and tests, where no mail server exists). In Azure, <see cref="AcsEmailSender"/> is used instead.
/// </summary>
public sealed class SmtpEmailSender(IOptions<EmailOptions> options, IOptions<StorageOptions> storage, IWebHostEnvironment environment) : IEmailSender
{
    /// <summary>Where PickupDirectory mode writes messages.</summary>
    public string PickupDirectory =>
        Path.Combine(JobStore.ResolveRoot(storage.Value.Root, environment.ContentRootPath), options.Value.PickupDirectory);

    /// <inheritdoc />
    public async Task SendAsync(EmailMessage message, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(message);
        EmailOptions o = options.Value;
        using MailMessage mail = new()
        {
            From = new MailAddress(o.From, o.FromName),
            Subject = message.Subject,
            Body = message.TextBody,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8,
            IsBodyHtml = false,
        };
        mail.To.Add(new MailAddress(message.To));
        if (message.ReplyTo is string replyTo)
        {
            mail.ReplyToList.Add(new MailAddress(replyTo));
        }

        if (message.HtmlBody is string html)
        {
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, "text/html"));
        }

        if (message.AttachmentPath is string path)
        {
            mail.Attachments.Add(new Attachment(path, "application/zip") { Name = message.AttachmentName ?? Path.GetFileName(path) });
        }

        using SmtpClient client = new();
        if (string.Equals(o.Mode, "PickupDirectory", StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(PickupDirectory);
            client.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            client.PickupDirectoryLocation = PickupDirectory;
        }
        else
        {
            client.Host = o.Host;
            client.Port = o.Port;
            client.EnableSsl = o.EnableSsl;
            client.DeliveryMethod = SmtpDeliveryMethod.Network;
            if (!string.IsNullOrEmpty(o.UserName))
            {
                client.Credentials = new NetworkCredential(o.UserName, o.Password);
            }
        }

        await client.SendMailAsync(mail, cancellation).ConfigureAwait(false);
    }
}
