using Azure;
using Azure.Communication.Email;
using Azure.Identity;
using Microsoft.Extensions.Options;
using AcsMessage = Azure.Communication.Email.EmailMessage;

namespace Uxc.Web.Services;

/// <summary>An email could not be handed over for delivery; the inner exception says why.</summary>
public sealed class EmailSendException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Sends email through Azure Communication Services Email (<c>Email:Mode=AzureCommunicationServices</c>).
/// <para>
/// In Azure it signs in with the App Service's managed identity (<see cref="DefaultAzureCredential"/>), so no password
/// or key is stored anywhere: give the identity a role on the Communication Services resource and set
/// <see cref="EmailOptions.Endpoint"/>. Locally the same credential uses your <c>az login</c>. A connection string
/// (<see cref="EmailOptions.ConnectionString"/>, which holds an access key) is accepted for testing.
/// </para>
/// <para>
/// The sender, <see cref="EmailOptions.From"/>, must be a MailFrom address of a domain verified in Azure (for example
/// no-reply@somockup.com). Its display name is configured on that MailFrom address in Azure;
/// <see cref="EmailOptions.FromName"/> is used by SMTP only.
/// </para>
/// </summary>
public sealed class AcsEmailSender : IEmailSender
{
    private readonly EmailClient _client;
    private readonly EmailOptions _options;

    /// <summary>Creates the sender from configuration.</summary>
    public AcsEmailSender(IOptions<EmailOptions> options)
        : this(CreateClient(options.Value), options)
    {
    }

    /// <summary>Creates the sender over <paramref name="client"/> (tests).</summary>
    internal AcsEmailSender(EmailClient client, IOptions<EmailOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _client = client;
        _options = options.Value;
    }

    /// <summary>
    /// Sends <paramref name="message"/> and waits until Azure has accepted it for delivery (the status Succeeded means
    /// handed to the mail system, not read). Throws <see cref="EmailSendException"/> otherwise, so the delivery worker
    /// retries.
    /// </summary>
    public async Task SendAsync(EmailMessage message, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(message);
        AcsMessage mail = await ToAcsAsync(message, _options, cancellation).ConfigureAwait(false);
        EmailSendOperation operation;
        try
        {
            operation = await _client.SendAsync(WaitUntil.Completed, mail, cancellation).ConfigureAwait(false);
        }
        catch (RequestFailedException e)
        {
            throw new EmailSendException($"Azure Communication Services refused the email ({e.Status} {e.ErrorCode}).", e);
        }
        catch (AuthenticationFailedException e)
        {
            throw new EmailSendException(
                "Could not sign in to Azure Communication Services: check the App Service's managed identity and its role on the Communication Services resource.", e);
        }

        if (!operation.HasValue || operation.Value.Status != EmailSendStatus.Succeeded)
        {
            string status = operation.HasValue ? operation.Value.Status.ToString() : "no result";
            throw new EmailSendException($"Azure Communication Services did not send the email (operation {operation.Id}: {status}).");
        }
    }

    /// <summary>The Azure client for <paramref name="options"/>: connection string, else the endpoint with the managed identity.</summary>
    internal static EmailClient CreateClient(EmailOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return !string.IsNullOrWhiteSpace(options.ConnectionString)
            ? new EmailClient(options.ConnectionString)
            : new EmailClient(new Uri(options.Endpoint), new DefaultAzureCredential());
    }

    /// <summary>The Azure form of <paramref name="message"/>.</summary>
    internal static async Task<AcsMessage> ToAcsAsync(EmailMessage message, EmailOptions options, CancellationToken cancellation)
    {
        EmailContent content = new(message.Subject) { PlainText = message.TextBody, Html = message.HtmlBody };
        AcsMessage mail = new(options.From, new EmailRecipients([new EmailAddress(message.To)]), content);
        if (message.ReplyTo is string replyTo)
        {
            mail.ReplyTo.Add(new EmailAddress(replyTo));
        }

        if (message.AttachmentPath is string path)
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellation).ConfigureAwait(false);
            mail.Attachments.Add(new EmailAttachment(message.AttachmentName ?? Path.GetFileName(path), "application/zip", BinaryData.FromBytes(bytes)));
        }

        return mail;
    }
}
