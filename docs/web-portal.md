# Web portal (`web/Uxc.Web`)

An ASP.NET Core MVC site that sells uxc conversions: one PNG/JPEG mock-up in, one HTML package out, **USD 5 per
mock-up, charged only when the measured fidelity reaches the configured bar (95% as shipped)**. The `uxc` console
application is unchanged and still ships on its own (`src/Uxc.Cli`). The portal does not load the compiler in-process.
It runs the `uxc` executable as a child process: `uxc generate <input> --out <dir> --threshold <bar> --json`.

**The bar.** `Conversion:FidelityThreshold` sets it anywhere from **0.95 to 0.999 (95% to 99.9%)**, in whole tenths of
a percent (0.95, 0.985, 0.999); any other value stops the site starting. Every label (landing page, FAQ, About,
policies, result and payment pages, the Razorpay description, structured data) shows `ConversionOptions.Bar`, so
changing the setting changes them all. A job keeps the bar it was judged on. `tools/web/build_examples.py` and
`tools/web/build_images.py` read the same setting from `appsettings.json`; rerun them after changing it.

## Pages

| Address | What it is |
| --- | --- |
| `/` | Landing page and **wizard step 1, Your details**: the "&lt;bar&gt; fidelity guaranteed or no money is taken" badge; name, email, company (optional) and billing address |
| `/upload` | **Step 2, Upload & convert**: the single-file PNG/JPEG picker, the terms checkbox and **Convert**, with an upload progress bar (redirects to step 1 without details) |
| `/jobs/{id}` | **Step 3, Result**: a conversion progress bar, then either **Congratulations** with the measured fidelity and **Continue to payment** (bar reached), or **why &lt;bar&gt; fidelity could not be achieved** (nothing charged) |
| `/jobs/{id}/pay` | **Step 4, Payment**: order summary, billing details and the Razorpay button (for a job that reached the bar, or one below it bought as it is, which needs a ticked confirmation) |
| `/examples` | Worked examples: golden mock-ups next to the page uxc generated, with the measured fidelity (and two that fell short) |
| `/faq` | Frequently asked questions, with FAQPage structured data |
| `/about` | The service, how fidelity is measured, payments and privacy |
| `/contact` | Contact Us form (saved under `App_Data/contact/` and emailed to `Portal:SupportEmail`); shows `Portal:LegalName`, `PostalAddress`, `SupportPhone` |
| `/terms`, `/privacy`, `/refunds`, `/delivery` | Terms & Conditions, Privacy Policy, Refund & Cancellation Policy, Shipping & Delivery Policy (see [Razorpay](#razorpay)) |
| `/webhooks/razorpay` | Razorpay webhook (signature-checked) |
| `/robots.txt`, `/sitemap.xml` | For search engines (see [Search engines](#search-engines)) |

## How a job flows

1. **Details.** Step 1 checks the customer's details and keeps them in an encrypted, signed cookie for 4 hours
   (ASP.NET Data Protection; keys under `<Storage:Root>/keys`). Step 2 reads them from there, and going back to step 1
   pre-fills them.
2. **Upload.** Checks the email address again. Checks the file by its bytes, not its name: it must be PNG or JPEG, at most
   10 MB and 4096 × 8192 px (12 MP). The job gets an unguessable 128-bit id, which is also the customer's access key.
3. **Convert.** A bounded queue (25 jobs) feeds `MaxConcurrent` uxc processes. A run that exceeds `TimeoutMinutes` is
   killed together with its whole process tree.
4. **Decide.** The score decides. The job is sold when uxc completed (exit 0, or 1 for "not accepted"), the page was
   rendered and validated, the visual similarity is ≥ the configured bar (0.95 to 0.999), and `index.html` exists. uxc's
   own acceptance also needs its hard gate clear (no meaningful region missing); the portal does not, and does not
   mention missing regions on a sold result (they still appear among the reasons of one below the threshold). Otherwise the job is `FidelityNotMet` or
   `Failed`, and the page lists the reasons. They come
   from `validation-report.json` (differences grouped by colour, position, size, border, text, missing or unexpected
   content, with example regions) and from uxc's error envelope, with server paths removed.
   **Buying below the bar.** A `FidelityNotMet` job that produced a measured page (`PaymentService.CanBuyAsIs`) offers
   "Buy it as it is". The order needs `acceptBelowGuarantee=true` (a checkbox on the payment page; without it `/order`
   answers 400), which records `AcceptedBelowGuaranteeAt`; only such a job's payment counts, and it sets
   `BoughtBelowGuarantee`. It stays archived as `fidelityNotMet` (`MetGuarantee` is false). A `Failed` job can never be bought.
5. **Pay.** The Razorpay order is created on the server. The amount and currency come from configuration, never from
   the browser. The Checkout signature is verified, and Razorpay is then asked for the payment. Only `captured`
   payments with the right order, amount and currency count; `authorized` payments are captured first. The webhook
   (`payment.captured`, `order.paid`) covers customers who close the tab first. Marking a job paid is idempotent.
6. **Deliver.** The output is zipped (`html/…` plus a README, and `MANUAL-FIXES.txt` for a page bought below the bar)
   and emailed (see [Email](#email)): as an attachment up to
   7 MB with Azure Communication Services (15 MB over SMTP), otherwise as a download link. Failed sends are retried up
   to 5 times. Paid customers can also download from the job page. For a page bought below the bar, the email, the job
   page and `MANUAL-FIXES.txt` list the manual fixes (`Services/ManualFixes.cs`): parts of the mock-up missing from the
   page first, then fonts uxc could not identify (from its warnings), then each remaining difference pinned to the
   smallest element of `source-map.json` that holds it, naming its CSS class and its box in the mock-up; at most 20.
7. **Archive.** Every finished conversion is copied to Azure Blob Storage (see [Archive](#archive)).
8. **Forget.** Local copies are deleted after `Storage:RetentionDays` (7), but never before they are archived.

## Archive

As soon as a conversion has its verdict, a background worker writes it to one of two blob containers. Folders are
named by the day the conversion finished (UTC), with one sub-folder per job:

```text
failures/                                   below the bar, or the conversion failed
  2026-11-26/
    <jobId>/
      mockup-<original name>.png|jpg        the customer's original upload
      customer.json                         name, email, company, billing address
      reasons.txt                           the reasons, readable (as shown to the customer)
      reasons.json                          the same, structured: outcome, score, threshold, sizes, dates, customer
      uxc-result.json                       uxc's JSON verdict (exit code, error)
      uxc-stderr.txt                        uxc's warnings and errors
      validation-report.json                the fidelity report (when the page was rendered)
      render.png                            the browser's screenshot (when there is one)

successful/                                 the bar or more
  2026-11-26/
    <jobId>/
      <name>-html.zip                       the real package, the same zip the customer receives
      customer.json                         name, email, company, billing address
      mockup-<original name>.png|jpg        the original upload
      validation-report.json                the fidelity report
      summary.json                          score, threshold, sizes, dates, customer
```

- A job is archived when it is converted, **whether or not it is paid for**. `successful/` therefore also holds
  packages that were never bought; `summary.json` does not say whether payment followed.
- The marker file (`reasons.json` or `summary.json`) is written last. A folder without it is an upload that was
  interrupted; it is completed on the next retry, which overwrites.
- Failed uploads are retried with growing delays (up to `Archive:MaxAttempts`, 8). Unarchived jobs are queued again
  after a restart, and retention keeps them on disk until they are archived.
- Archiving never delays or blocks the customer: conversion, payment and delivery do not wait for it.
- The containers are created automatically, as private (no public access).

Settings (`Archive` section):

| Setting | Meaning |
| --- | --- |
| `Mode` | `AzureBlob` (default), `FileSystem` (the same layout under `App_Data/archive/`; the Development default), or `None` |
| `ConnectionString` | The storage account connection string, **or** leave empty and set `AccountUrl` |
| `AccountUrl` | `https://<account>.blob.core.windows.net`, authenticated with DefaultAzureCredential: a managed identity in Azure (give it **Storage Blob Data Contributor** on the account), or your `az login` locally |
| `FailuresContainer`, `SuccessfulContainer` | `failures`, `successful` |
| `MaxAttempts` | Retries per job (8) |

With `Mode=AzureBlob` the site refuses to start without `ConnectionString` or `AccountUrl`.

To test against Azure itself, use the Azurite emulator. Start it with
`npx azurite-blob --inMemoryPersistence --skipApiVersionCheck`, then run
`UXC_AZURITE=1 dotnet test web/Uxc.Web.Tests --filter AzureBlobArchiveStoreTests`.

**Privacy.** The archive keeps customer images, results and email addresses beyond the 7-day retention. The About
page says so. Set an Azure lifecycle-management rule on the two containers if you want them to expire, and cover the
archive in your privacy policy.

## Progress bars

- **Upload:** real progress, the bytes sent.
- **Conversion:** an **estimate**. uxc reports nothing until it finishes, so the bar follows the time since the
  converter started against an estimate from the image's size (`ConversionEstimate`, about 12 s per megapixel). It
  eases towards 95% and completes only when the verdict arrives. The stages under the bar (uploaded, converter
  assigned, converting, result) are real.

## Search engines

What the site does for search engines and link previews:

- **Metadata per page.** Each public page (`/`, `/examples`, `/faq`, `/about`, `/contact`) has its own `<title>` and
  description, a canonical link, Open Graph and Twitter card tags with `img/og-card.png` (1200 × 630), and schema.org
  JSON-LD: the landing page publishes the WebSite, the Organization and the converter as a WebApplication with its
  price; the FAQ publishes FAQPage; the others a breadcrumb. No ratings or reviews are published: there are none yet.
- **One address per page.** Canonical links and the sitemap are built from `Portal:PublicBaseUrl` (required outside
  Development), never from the request's Host header. `Portal:RedirectToPublicHost=true` also sends requests on any
  other host name (`www.`, the bare domain, the cloud host's own name) to the public address with a 301; the webhook is
  exempt.
- **Private pages stay out of results.** Result, payment and upload pages, the error page and the generated demo pages
  under `/examples/*/live/` send `X-Robots-Tag: noindex, nofollow` (and a robots meta tag). `robots.txt` deliberately
  does not block them: a crawler that may not fetch a page never sees its noindex. Missing pages return a real 404.
- **Speed.** Versioned static files (`?v=` from `asp-append-version`) are cached for a year, other static files for a
  day; example images carry their size, so the page does not shift while they load.
- **Icons.** `favicon.ico`, `favicon.svg`, an Apple touch icon and a web manifest with 192 and 512 px icons.

The examples and images are generated, not hand-made:

```powershell
python -I tools/web/build_examples.py   # converts the chosen goldens with the Release uxc; writes wwwroot/examples/
python -I tools/web/build_images.py     # renders favicon.ico, the touch/manifest icons and og-card.png with the pinned Chrome
```

Edit the list of goldens and their titles in `build_examples.py`, the card in `tools/web/og-card.html` (it shows the
domain, somockup.com) and the icon in `wwwroot/favicon.svg`, then run the scripts again.

After launch: verify the domain in Google Search Console and Bing Webmaster Tools and submit
`https://<site>/sitemap.xml`; check a page with the Rich Results Test and a link preview with the platforms' card
validators. Ranking itself comes from content and links: more examples, guides (for example how to export a Figma
frame for conversion) and mentions on other sites.

## Going live on somockup.com

The shipped `appsettings.json` is set up for the domain: `Portal:PublicBaseUrl` is `https://somockup.com` (the bare
domain is the one address search engines index), `Portal:RedirectToPublicHost` is `true` (so `www.somockup.com` and the
cloud host's own name answer with a 301 to it), the brand is **SoMockup**, and mail uses `support@somockup.com` and
`no-reply@somockup.com`. Development keeps `https://localhost:5001` and does not redirect.

DNS at GoDaddy (Domain → DNS → DNS Records), shown for Azure App Service; other hosts are analogous:

| Type | Name | Value | Purpose |
| --- | --- | --- | --- |
| A | `@` | the app's inbound IP address (App Service → Custom domains) | somockup.com → the site |
| TXT | `asuid` | the app's Custom Domain Verification ID | proves ownership of somockup.com to Azure |
| CNAME | `www` | `<app>.azurewebsites.net` | www.somockup.com → the site (then 301 to the bare domain) |
| TXT | `asuid.www` | the same verification ID | proves ownership of www |
| TXT | `@` | `google-site-verification=…` | Google Search Console (Domain property) |

- Add both host names under App Service → Custom domains with a **managed certificate** each, and turn on **HTTPS
  Only**. Set `Portal__BehindProxy=true`: App Service terminates TLS, and without forwarded headers the app would not
  know requests were https (secure cookies, the HTTPS redirect).
- Do **not** use GoDaddy's domain forwarding "with masking": it shows the site inside a frame, which search engines
  index as an empty page and which the site refuses (`X-Frame-Options: DENY`). Plain DNS records as above are all you
  need; the app itself redirects www.
- Point the App Service health check at `/healthz`. It answers 200 on any host name, is never redirected and is not
  indexed.
- **Mail.** Outgoing mail goes through Azure Communication Services (see [Email](#email)), which needs its own DNS
  records for somockup.com. Separately, create `support@somockup.com` (a mailbox, or GoDaddy email forwarding to an
  inbox you read): it is shown on Contact Us, published in the structured data, and receives the contact form.
- **After launch.** Add `somockup.com` as a Domain property in Google Search Console (the TXT record above) and submit
  `https://somockup.com/sitemap.xml`; import the site into Bing Webmaster Tools from Search Console. Check
  `https://somockup.com/` in the Rich Results Test and a link preview in the social networks' card validators.
- Once https works everywhere and will stay that way, you may raise HSTS to two years with `includeSubDomains; preload`
  and submit the domain to hstspreload.org; it is hard to undo, so it is not on by default.

## Razorpay

**How payments work.**
1. A job that reached the bar shows **Pay** on `/jobs/{id}/pay`.
2. The server creates a Razorpay order for the price and currency of the customer's billing country (below).
3. Razorpay Checkout opens, pre-filled with the customer's name and email.
4. The server verifies the Checkout signature, then fetches the payment from Razorpay. It accepts the payment only when
   it is `captured` for that order, amount and currency; an `authorized` payment is captured first.
5. The webhook (`payment.captured`, `order.paid`) covers customers who close the tab first.
6. Marking a job paid happens once, and delivery follows.

**Prices.** `Pricing:AmountMinorUnits`/`Currency` is the default (USD 5). `Pricing:Countries` overrides it per billing
country (the Country entered in step 1). The shipped setting charges **India ₹500 in INR**: Indian cards, UPI,
netbanking and wallets generally cannot pay an order in a foreign currency, while international cards can pay INR.

```json
"Pricing": { "AmountMinorUnits": 500, "Currency": "USD", "AsIsAmountMinorUnits": 400,
             "Countries": { "India": { "AmountMinorUnits": 50000, "Currency": "INR", "AsIsAmountMinorUnits": 40000 } } }
```

`AsIsAmountMinorUnits` is the price of a page bought as it is, below the bar: USD 4 (one dollar less) and ₹400 (₹100
less) as shipped. 0 charges the full price; a value above the full price stops the site starting.

The price is fixed when the order is created, and the payment is checked against that order's amount and currency.

**Settings.** `Razorpay:KeyId`, `Razorpay:KeySecret` and `Razorpay:WebhookSecret`. In Azure, `azure-deploy/deploy.ps1`
stores the key id and key secret as the web app's settings (`Razorpay__KeyId`, `Razorpay__KeySecret`; asked for on
the first run, carried over on later runs, live keys only) and the webhook secret in Key Vault. To change the keys,
run `az webapp config appsettings set --resource-group <group> --name <app> --settings Razorpay__KeyId=rzp_live_... Razorpay__KeySecret=...` (the app restarts with them; later runs keep them).

**In the Razorpay Dashboard** (by you):
1. Complete activation (KYC) and add `https://somockup.com` as the business website. The review checks the website's
   Contact Us details (legal name, address, phone: `Portal:LegalName`, `PostalAddress`, `SupportPhone`) and the four
   policy pages, which are linked from every page's footer.
2. Enable **International Payments**, so USD orders can be paid with foreign cards.
3. *Account & Settings → API Keys*: generate the **live** key; the secret is shown once.
4. *Account & Settings → Webhooks → Add*: URL `https://somockup.com/webhooks/razorpay`, the events `payment.captured`
   and `order.paid`, and the webhook secret you gave the deployment.
5. Optionally, *Payment Capture → Automatic*. The portal captures authorized payments itself anyway.

**The policy pages are drafts written from how the site works.** Have them reviewed. They state that:
- the price includes any applicable taxes;
- Indian law governs;
- refunds cover duplicate and undelivered payments only;
- replies come within two business days.

Change the wording in `Views/Policies/` and the date in `PoliciesController.Updated`.

## Email

In Azure the site sends mail with **Azure Communication Services Email** (`Email:Mode=AzureCommunicationServices`, the
default in `appsettings.json`), signed in with the App Service's **managed identity**: there is no SMTP password or
access key anywhere. Development writes `.eml` files instead (`PickupDirectory`), and `Smtp` remains for any other
SMTP relay (`Email__Host`, `Email__Port`, `Email__UserName`, `Email__Password`).

One-time setup in the Azure portal:

1. **Email Communication Services** resource → *Provision domains* → *Add domain* → *Custom domain* `somockup.com`.
   The portal lists the DNS records to add at GoDaddy: a domain-verification TXT, an SPF TXT and two DKIM CNAMEs
   (`selector1-azurecomm-prod-net._domainkey`, `selector2-…`). Add them exactly as shown and verify each.
   A domain may have only **one** SPF record: if GoDaddy email also sends for somockup.com, merge both `include:`
   entries into a single `v=spf1 … -all` record. Add DMARC yourself, for example
   `TXT _dmarc "v=DMARC1; p=none; rua=mailto:support@somockup.com"`.
2. On the verified domain, open *MailFrom addresses* and add `no-reply` with the display name **SoMockup** (the
   display name comes from here; `Email:FromName` applies to SMTP only).
3. **Communication Services** resource (choose the data location you need) → *Email* → *Domains* → *Connect domain*:
   connect `somockup.com`. Its *Overview* shows the **endpoint**, `https://<resource>.<geography>.communication.azure.com`.
4. **App Service** → *Identity* → turn on the **system-assigned** identity. On the Communication Services resource,
   *Access control (IAM)* → give that identity a role that can send email: the built-in
   **Communication and Email Service Owner**, or a custom role with `Microsoft.Communication/CommunicationServices/Read`,
   `Microsoft.Communication/CommunicationServices/Write` and `Microsoft.Communication/EmailServices/write` (check the
   current Azure documentation for the narrowest role).
5. App Service settings: `Email__Endpoint` = that endpoint (and `Email__From` if not `no-reply@somockup.com`). A
   user-assigned identity also needs `AZURE_CLIENT_ID` set to its client id.

Then:

- The site refuses to start in this mode without an `https` endpoint (or a connection string).
- New Communication Services resources start with low sending limits; ask Azure support for an increase before
  launch if you expect volume.
- Azure limits a whole email to 10 MB by default, so packages over 7 MB (the attachment grows by a third when encoded)
  are sent as a download link.
- A send counts as done only when Azure reports **Succeeded**; anything else (a refusal, a sign-in failure, a failed
  status) is retried by the delivery worker, up to `Email:MaxDeliveryAttempts`. A failed Contact Us mail never loses the
  message: it is saved under `App_Data/contact/` first.
- To try it locally, `az login` with an account that has the role, set `Email__Mode=AzureCommunicationServices` and
  `Email__Endpoint`, and run in Development. `Email__ConnectionString` (contains an access key) also works for a quick
  test, but keep it out of the repository and out of production.

## Run it locally

```powershell
dotnet build src/Uxc.Cli -c Release -p:WarningsNotAsErrors="NU1902%3BNU1903"   # the portal finds this build itself
dotnet run --project web/Uxc.Web                                               # https://localhost:5001
```

Development settings (`appsettings.Development.json`) **simulate payments**: a "Simulate payment" button appears in
place of Razorpay. Emails are written as `.eml` files to `web/Uxc.Web/App_Data/mail/`. Simulation is refused outside
Development.

To try real Razorpay test mode locally, keep secrets out of the repository:

```powershell
cd web/Uxc.Web
dotnet user-secrets init
dotnet user-secrets set Razorpay:Mode Live
dotnet user-secrets set Razorpay:KeyId rzp_test_xxx
dotnet user-secrets set Razorpay:KeySecret xxx
```

Tests: `dotnet test web/Uxc.Web.Tests`. They host the site in memory with a fake converter and a fake gateway, so
they need no Chrome, OCR data or network.

## Deploy

**To Azure:** run `azure-deploy/deploy.ps1 -SubscriptionId <guid> -TenantId <guid>`. It creates every resource
(App Service, registry, storage, Key Vault, Communication Services Email), builds the Linux container image with uxc
and the pinned Chrome and OCR data, and finishes the somockup.com domain and email setup on a second run, once the DNS
records it prints are in place. See [azure-deploy/README.md](../azure-deploy/README.md).

**Anywhere else**, by hand:

1. **Converter host.** Publish the CLI and install it with its `rules/` and `vendor/` folders, the pinned Chrome
   (`external/cssimg/tools/fetch-chrome.ps1`) and the OCR data (`tools/fetch-tessdata.ps1`). This is the same setup as
   a stand-alone uxc install (see the README quick start). Check it with `uxc generate <mock-up> --out <dir>`.
2. **Portal.** `dotnet publish web/Uxc.Web -c Release -o <dir>`, then set (environment variables use `__` for `:`):

   | Setting | Value |
   | --- | --- |
   | `Conversion__Executable` | Full path to `uxc.exe` / `uxc` |
   | `Razorpay__KeyId`, `Razorpay__KeySecret` | Live keys (required outside Development; startup fails without them) |
   | `Razorpay__WebhookSecret` | The secret of the dashboard webhook for `https://<site>/webhooks/razorpay` |
   | `Email__Endpoint` | The Azure Communication Services endpoint (see [Email](#email)); the managed identity signs in, no secret |
   | `Email__Mode`=`Smtp` with `Email__Host`, `Email__Port`, `Email__UserName`, `Email__Password` | Only if you use an SMTP relay instead |
   | `Portal__PublicBaseUrl` | `https://somockup.com` (already in appsettings.json; required: canonical links, sitemap, social cards and email links) |
   | `Portal__RedirectToPublicHost` | `true` to 301 other host names (www/bare domain, the cloud host name) to `PublicBaseUrl` |
   | `Portal__SupportEmail`, `Portal__LegalName`, `Portal__PostalAddress` | Shown on Contact Us; payment gateways require them |
   | `Portal__BehindProxy` | `true` behind nginx/IIS/a load balancer that sets `X-Forwarded-*` (the app must then be reachable only through the proxy) |
   | `Storage__Root` | A persistent, backed-up data directory |
   | `Archive__ConnectionString` or `Archive__AccountUrl` | The storage account for the `failures` and `successful` containers (required) |
3. **Razorpay dashboard.** Enable **International payments** (needed to charge USD). Add the webhook with the events
   `payment.captured` and `order.paid`. Set payment capture to automatic.
4. **Size the box for the converter.** Large mock-ups need gigabytes of memory and tens of seconds each (see
   `docs/` performance notes). Keep `Conversion__MaxConcurrent` at 1 unless the host has the memory for more.

## Security notes

- Every form and AJAX call is antiforgery-protected. The webhook is protected by its HMAC signature instead.
- Per-IP rate limits: 10 uploads/hour, 5 contact messages/hour, 300 job requests per 5 minutes.
- Uploads are never served back except the customer's own mock-up and the render screenshot. The HTML is released only
  after payment.
- HSTS and an HTTPS redirect are on outside Development, plus `nosniff`, `X-Frame-Options: DENY`, a referrer policy and
  a permissions policy. A Content-Security-Policy is not set yet. If you add one, allow `https://checkout.razorpay.com`
  (script) and `https://api.razorpay.com` (frames).
