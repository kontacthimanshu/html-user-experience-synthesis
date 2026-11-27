# Deploying SoMockup to Azure

`deploy.ps1` creates everything the portal needs in an Azure subscription, builds the container image in Azure, and
runs it on App Service. It is safe to run again: that is how you deploy a new version, and how the domain and email
setup is finished once the DNS records exist.

```powershell
./azure-deploy/deploy.ps1 -SubscriptionId <subscription-guid> -TenantId <tenant-guid> `
    -LegalName '<your legal business name>' -PostalAddress "<street>`n<city> <PIN>`nIndia" -SupportPhone '+91 ...'
```

| File | What it is |
| --- | --- |
| `deploy.ps1` | The script: sign-in, resources, image build, start, custom domain, email domain |
| `main.bicep` | The Azure resources and the app's settings |
| `Dockerfile` | The image: the portal plus uxc, the pinned Chrome and OCR data, on Ubuntu 26.04 |
| `chrome-no-sandbox.sh` | Starts the pinned Chrome inside the container (see [Security](#security)) |

## Before you start

- **Azure CLI** 2.60 or later (`az version`), and **PowerShell** 5.1 (Windows) or 7 (any system). Docker is not needed:
  the image is built in Azure Container Registry.
- A **git clone with the submodule**: `git submodule update --init` (the build records the cssimg commit).
- On the subscription: **Owner**, or **Contributor** plus **User Access Administrator**, because the script assigns
  roles to the app's managed identity.
- Your **Razorpay live** key id and key secret, and a webhook secret of your choosing. The first run asks for them.
  The key id and key secret are stored as the web app's own settings (`Razorpay__KeyId`, `Razorpay__KeySecret`), not
  in Key Vault; later runs carry them over unchanged. Only a live key (`rzp_live_`) is accepted. The webhook secret
  is kept in Key Vault.
- Your business details for Contact Us and the policy pages, which Razorpay checks: `-LegalName`, `-PostalAddress`
  (use `` `n `` for line breaks), `-SupportPhone`.
- Access to the **GoDaddy DNS** of somockup.com.

## What it creates

All in one resource group (default `rg-somockup`, region `centralindia`; change with `-ResourceGroup`, `-Location`):

| Resource | Purpose |
| --- | --- |
| App Service plan, Linux, **P1v3**, 1 instance | Runs the container. Conversions need memory; one instance, because jobs and payments are kept on the app's `/home` storage |
| Web app (custom container) with a **system-assigned managed identity** | The portal; health check `/healthz`; HTTPS only; FTP and basic-auth publishing off |
| Container Registry (Basic) | The `somockup-web` image; the app pulls it with its identity (AcrPull) |
| Storage account | The archive containers `failures` and `successful`; no shared keys, no public access (Storage Blob Data Contributor) |
| Key Vault (RBAC) | `razorpay-webhook-secret`, read through a Key Vault reference (Key Vault Secrets User). Older deployments also hold `razorpay-key-id` and `razorpay-key-secret`, which are no longer read |
| Email Communication Services, with an Azure-managed domain and `somockup.com` | Sending email; `no-reply@somockup.com` once the domain is verified |
| Communication Services | The email endpoint the app sends through, with its identity (Contributor on that resource only) |
| Log Analytics workspace | The app's console, HTTP and platform logs (30 days) |

The only credentials in the app's settings are the Razorpay key id and key secret; everything else signs in with the
managed identity.

The P1v3 plan is the main cost; the registry, storage, Key Vault, logs and email are small at low volume. Use
`-AppServiceSku P0v3` for a cheaper trial (less memory: large mock-ups may fail).

## How a deployment goes

**First run.** The script signs in to the tenant, registers the resource providers, deploys `main.bicep`, builds the
image (10 to 20 minutes), starts the app and waits for it. The site then answers on
`https://<app>.azurewebsites.net`, sends email from an Azure address (`DoNotReply@….azurecomm.net`), and tells search
engines to stay away. At the end it prints the DNS records to add:

| Purpose | Type | Name | Value |
| --- | --- | --- | --- |
| Website | A | `@` | the app's IP address |
| Website | TXT | `asuid` | the app's domain verification id |
| Website | CNAME | `www` | `<app>.azurewebsites.net` |
| Website | TXT | `asuid.www` | the same verification id |
| Email | TXT | `@` | `ms-domain-verification=…` |
| Email | TXT | `@` | `v=spf1 include:spf.protection.outlook.com -all` |
| Email | CNAME | `selector1-azurecomm-prod-net._domainkey` | as printed |
| Email | CNAME | `selector2-azurecomm-prod-net._domainkey` | as printed |
| Email | TXT | `_dmarc` | `v=DMARC1; p=none; rua=mailto:support@somockup.com` |

The exact values come from your resources. Add them at GoDaddy (My Products → somockup.com → DNS):

- Delete GoDaddy's default **Parked** A record for `@`, and turn off any **domain forwarding**.
- A domain may have only **one SPF** record. If one already exists, for example for GoDaddy email, merge the
  `include:` entries into it instead of adding a second.

**Second run**, after the records resolve (minutes to a few hours). The script:
- binds `somockup.com` and `www.somockup.com` with free managed certificates;
- asks Azure to verify the email domain;
- adds the `no-reply` sender.

It then switches the app to `https://somockup.com`, which redirects `www` and the azurewebsites.net name to it. Search
engines are allowed in, and mail is sent as `no-reply@somockup.com` (display name SoMockup). Anything still pending
is printed again, so you can keep running it until everything is done.

**Later runs** build and deploy the current working tree as a new image. The Razorpay key id and key secret are
read from the running app and kept; to change them, run `az webapp config appsettings set --resource-group <group> --name <app> --settings Razorpay__KeyId=rzp_live_... Razorpay__KeySecret=...` (the app restarts with them; later runs keep them). Pass `-RazorpayWebhookSecret` only to
change the webhook secret. `-LegalName` and
`-PostalAddress` are app settings: pass them on every run. `-SkipBuild` redeploys settings and resources without
building.

## After the site is live

1. **Razorpay dashboard** → Webhooks:
   - add `https://somockup.com/webhooks/razorpay` with the events `payment.captured` and `order.paid`;
   - use the webhook secret you gave the script;
   - enable **international payments**.
2. Create the mailbox or forwarding for **support@somockup.com**. It is shown on Contact Us and receives the contact form.
3. Ask Azure support to raise the **email sending limits** before launch. New Communication Services resources start low.
4. Add the site to **Google Search Console** and submit `https://somockup.com/sitemap.xml`.

## Troubleshooting

- **Logs:** `az webapp log tail --resource-group rg-somockup --name <app>`, or the Log Analytics workspace.
- **The image build fails:** the log is printed.
  - *Chrome is missing libraries:* add the named Ubuntu package to the runtime stage of the `Dockerfile`.
  - *Package version not found:* Ubuntu replaced a pinned OCR package. Update `linuxPackages` in
    `tools/tessdata-version.json`, as the Linux CI job also requires.
  - *uxc self-test failed:* the converter could not reach 95% similarity (`SELFTEST_MIN`) on the golden `login-basic` in this image, which means Chrome, the fonts or OCR are broken in it. Do not
    deploy around it (`-SkipSelfTest`) without understanding why: customers' conversions would fail or fall short on that image.
- **ACR Tasks unavailable** (some free or trial subscriptions): build the `Dockerfile` with Docker from a staged
  context (`deploy.ps1 -StageOnly` prints one; pass `--build-arg CSSIMG_COMMIT=<commit>`), push it to the registry as
  `somockup-web:<tag>`, and rerun with `-SkipBuild -ImageTag <tag>`.
- **The app does not start:** the portal refuses to start with incomplete settings and says which one in the log.
  The usual cause is a Key Vault reference that cannot be read yet, while role assignments propagate. Run the script
  again, or restart the app.
- **A host name will not bind:** its CNAME/A record or its `asuid` TXT record is missing or not visible yet. Check
  with `nslookup -type=TXT asuid.somockup.com`.

## Security

- The app reaches the registry, storage, Key Vault and email with its managed identity. Razorpay secrets live only in
  Key Vault.
- Chrome runs with `--no-sandbox`, because App Service containers cannot give it its own sandbox. It only renders
  pages that uxc generated, from 127.0.0.1, under a Content-Security-Policy of `'self'`; the container is the
  isolation boundary.
- The container runs as root, the App Service default for custom containers with `/home` storage.
- The plan has one instance. The portal keeps jobs, the order-to-job map and its Data Protection keys on the app's
  `/home` storage, which is not designed for several instances writing at once.

## Removing it

```powershell
az group delete --name rg-somockup
```

Key Vault is soft-deleted for 30 days. Running `deploy.ps1` again in that time recovers it, with its secrets;
`az keyvault purge --name <vault>` removes it for good.
