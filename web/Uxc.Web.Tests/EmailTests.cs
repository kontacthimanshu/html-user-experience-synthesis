using System.Net;
using Azure;
using Azure.Communication.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Uxc.Web.Services;
using AcsMessage = Azure.Communication.Email.EmailMessage;
using EmailMessage = Uxc.Web.Services.EmailMessage;

namespace Uxc.Web.Tests;

/// <summary>An Azure Communication Services client that records what it is asked to send and answers as told.</summary>
internal sealed class RecordingEmailClient : EmailClient
{
    public List<AcsMessage> Sent { get; } = [];

    public EmailSendStatus Status { get; set; } = EmailSendStatus.Succeeded;

    public Exception? Failure { get; set; }

    public WaitUntil? LastWait { get; private set; }

    public override Task<EmailSendOperation> SendAsync(WaitUntil wait, AcsMessage message, CancellationToken cancellationToken = default)
    {
        LastWait = wait;
        if (Failure is not null)
        {
            return Task.FromException<EmailSendOperation>(Failure);
        }

        Sent.Add(message);
        return Task.FromResult<EmailSendOperation>(new FinishedOperation(EmailModelFactory.EmailSendResult("op-1", Status)));
    }

    private sealed class FinishedOperation(EmailSendResult result) : EmailSendOperation
    {
        public override string Id => "op-1";

        public override EmailSendResult Value => result;

        public override bool HasValue => true;

        public override bool HasCompleted => true;
    }
}

/// <summary>A sender that always fails, as an unreachable mail service would.</summary>
internal sealed class FailingEmailSender : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellation) =>
        Task.FromException(new EmailSendException("The mail service is down."));
}

/// <summary>Azure Communication Services email and the choice of sender.</summary>
public sealed class EmailTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "uxc-email-tests", Guid.NewGuid().ToString("N"));

    public EmailTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static IOptions<EmailOptions> Acs() => Options.Create(new EmailOptions
    {
        Mode = EmailOptions.AzureCommunicationServicesMode,
        Endpoint = "https://somockup-mail.unitedstates.communication.azure.com",
        From = "no-reply@somockup.com",
    });

    [Fact]
    public async Task Sends_the_message_with_its_attachment_and_waits_for_Azure_to_accept_it()
    {
        string zip = Path.Combine(_folder, "package.zip");
        await File.WriteAllBytesAsync(zip, [1, 2, 3, 4]);
        RecordingEmailClient client = new();
        AcsEmailSender sender = new(client, Acs());

        await sender.SendAsync(new EmailMessage("ada@example.com", "Your HTML", "Plain body", "<p>HTML body</p>", zip, "login-html.zip", "support@somockup.com"), CancellationToken.None);

        AcsMessage sent = Assert.Single(client.Sent);
        Assert.Equal(WaitUntil.Completed, client.LastWait);
        Assert.Equal("no-reply@somockup.com", sent.SenderAddress);
        Assert.Equal("ada@example.com", Assert.Single(sent.Recipients.To).Address);
        Assert.Equal("support@somockup.com", Assert.Single(sent.ReplyTo).Address);
        Assert.Equal("Your HTML", sent.Content.Subject);
        Assert.Equal("Plain body", sent.Content.PlainText);
        Assert.Equal("<p>HTML body</p>", sent.Content.Html);
        EmailAttachment attachment = Assert.Single(sent.Attachments);
        Assert.Equal("login-html.zip", attachment.Name);
        Assert.Equal("application/zip", attachment.ContentType);
        Assert.Equal([1, 2, 3, 4], attachment.Content.ToArray());
    }

    [Fact]
    public async Task A_message_Azure_did_not_send_is_reported_so_delivery_retries()
    {
        RecordingEmailClient client = new() { Status = EmailSendStatus.Failed };
        AcsEmailSender sender = new(client, Acs());

        EmailSendException e = await Assert.ThrowsAsync<EmailSendException>(() =>
            sender.SendAsync(new EmailMessage("ada@example.com", "Subject", "Body"), CancellationToken.None));
        Assert.Contains("Failed", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_request_becomes_an_email_send_exception()
    {
        RecordingEmailClient client = new() { Failure = new RequestFailedException(403, "Forbidden", "AuthorizationFailed", null) };
        AcsEmailSender sender = new(client, Acs());

        EmailSendException e = await Assert.ThrowsAsync<EmailSendException>(() =>
            sender.SendAsync(new EmailMessage("ada@example.com", "Subject", "Body"), CancellationToken.None));
        Assert.Contains("403", e.Message, StringComparison.Ordinal);
        Assert.IsType<RequestFailedException>(e.InnerException);
    }

    [Fact]
    public void Attachments_are_capped_at_what_Azure_accepts()
    {
        Assert.Equal(7 * 1024 * 1024, Acs().Value.EffectiveMaxAttachmentBytes);
        Assert.Equal(15 * 1024 * 1024, new EmailOptions { Mode = "Smtp" }.EffectiveMaxAttachmentBytes);
        Assert.Equal(1024, new EmailOptions { Mode = EmailOptions.AzureCommunicationServicesMode, MaxAttachmentBytes = 1024 }.EffectiveMaxAttachmentBytes);
    }

    [Fact]
    public void The_managed_identity_client_is_built_without_any_secret()
    {
        EmailClient client = AcsEmailSender.CreateClient(Acs().Value);   // DefaultAzureCredential signs in lazily, on first send

        Assert.NotNull(client);
    }

    [Fact]
    public void Azure_mode_uses_the_Azure_sender()
    {
        using PortalFactory site = new(simulated: true);
        using WebApplicationFactory<Program> azure = site.WithWebHostBuilder(b =>
        {
            b.UseSetting("Email:Mode", EmailOptions.AzureCommunicationServicesMode);
            b.UseSetting("Email:Endpoint", "https://somockup-mail.unitedstates.communication.azure.com");
        });

        Assert.IsType<AcsEmailSender>(azure.Services.GetRequiredService<IEmailSender>());
        Assert.IsType<SmtpEmailSender>(site.Services.GetRequiredService<IEmailSender>());   // PickupDirectory in tests
    }

    [Theory]
    [InlineData("AzureCommunicationServices", "", "Email:Endpoint")]
    [InlineData("AzureCommunicationServices", "http://somockup-mail.communication.azure.com", "Email:Endpoint")]
    [InlineData("Carrier pigeon", "", "Email:Mode must be")]
    public void Incomplete_email_settings_stop_the_site_from_starting(string mode, string endpoint, string error)
    {
        using PortalFactory site = new(simulated: true);
        using WebApplicationFactory<Program> broken = site.WithWebHostBuilder(b =>
        {
            b.UseSetting("Email:Mode", mode);
            b.UseSetting("Email:Endpoint", endpoint);
        });

        OptionsValidationException e = Assert.Throws<OptionsValidationException>(() => broken.CreateClient());
        Assert.Contains(error, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Contact_message_is_kept_when_the_mail_service_is_down()
    {
        using PortalFactory site = new(simulated: true);
        using WebApplicationFactory<Program> down = site.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<IEmailSender>();
            s.AddSingleton<IEmailSender, FailingEmailSender>();
        }));
        HttpClient client = down.CreateClient();
        string page = await client.GetStringAsync(new Uri("/contact", UriKind.Relative));

        HttpResponseMessage r = await client.PostAsync(new Uri("/contact", UriKind.Relative), PortalFlowTests.Form(page, new()
        {
            ["Name"] = "Ada Lovelace", ["Email"] = "ada@example.com", ["Message"] = "Is a dashboard mock-up a good fit?",
        }));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);   // redirected to the thank-you state, not an error page
        Assert.Single(Directory.GetFiles(Path.Combine(site.Root, "contact"), "*.json"));
    }
}
