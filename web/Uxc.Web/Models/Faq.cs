using System.Globalization;

namespace Uxc.Web.Models;

/// <summary>One question on the FAQ page. Each answer paragraph is plain text, so the same text feeds the page and its structured data.</summary>
public sealed record FaqEntry(string Id, string Question, IReadOnlyList<string> Answer);

/// <summary>The FAQ page's questions, worded from the site's actual settings (price, limits, retention).</summary>
public static class Faq
{
    /// <summary>How customers with a country price pay, for example " Customers in India pay ₹500 in INR with UPI, ...".</summary>
    private static string Regional(PricingOptions pricing) => string.Concat(pricing.Countries.Select(c =>
    {
        Price price = new(c.Value.AmountMinorUnits, c.Value.Currency);
        return $" Customers in {c.Key} pay {price.Display} in {price.Currency}" + (price.IsRupees ? " with UPI, Indian cards, netbanking or wallets." : ".");
    }));

    /// <summary>The questions and answers, in page order.</summary>
    public static IReadOnlyList<FaqEntry> Entries(PricingOptions pricing, ConversionOptions conversion, StorageOptions storage, string brand)
    {
        ArgumentNullException.ThrowIfNull(pricing);
        ArgumentNullException.ThrowIfNull(conversion);
        ArgumentNullException.ThrowIfNull(storage);
        string price = pricing.Display;
        string bar = conversion.Bar;
        string megabytes = (conversion.MaxUploadBytes / (1024d * 1024)).ToString("0.#", CultureInfo.InvariantCulture);
        string megapixels = (conversion.MaxPixels / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture);

        return
        [
            new("what", $"What does {brand} do?",
            [
                $"{brand} converts a picture of a user interface, a PNG or JPEG mock-up, into a real web page: semantic HTML5 with Bootstrap 5.3 and a stylesheet measured from your pixels.",
                "Text boxes, buttons, checkboxes, drop-downs, tabs, tables, cards and navigation become the matching HTML elements, so the page works with a keyboard and a screen reader and you can keep building on it.",
            ]),
            new("fidelity", $"What does \"{bar} fidelity\" mean?",
            [
                "After converting your mock-up we open the generated page in a pinned version of Chrome at your image's width, take a screenshot and compare it with your image pixel by pixel. The visual similarity is that measured match, from 0% to 100%.",
                "It measures how closely the rendered page matches your image at your image's size. It is a measured score, not a claim that the page is perceptually identical.",
            ]),
            new("guarantee", $"What happens if my mock-up does not reach {bar}?",
            [
                $"You pay nothing. Payment is requested only when the measured similarity is at least {bar} and the page was generated and rendered successfully.",
                "Otherwise the result page shows the score and the reasons the guarantee could not be met, for example colours, positions or text that differ, so you can adjust the mock-up and try again.",
                $"If the page is still useful to you, you can choose to buy it as it is, for less: {pricing.AsIsSummary}. You then get the HTML package by download and email, with a list of the manual fixes still needed to match your mock-up, each naming the element, its CSS class and where it sits. The guarantee does not apply to a page bought as it is.",
            ]),
            new("pay-first", "Do I pay before I see the result?",
            [
                $"No. You enter your details, upload the mock-up and see the measured fidelity first. A result of {bar} or more offers the {price} payment; below it you pay nothing, unless you choose to buy the page as it is.",
            ]),
            new("price", "How much does it cost?",
            [
                $"{pricing.Summary}, charged once, for a conversion that reached {bar} fidelity, or one below it that you choose to buy as it is. There is no subscription and no account to create.",
            ]),
            new("files", "Which files can I upload?",
            [
                $"One PNG or JPEG image per conversion, up to {megabytes} MB, {conversion.MaxWidth} × {conversion.MaxHeight} pixels and {megapixels} megapixels.",
                "Exports from Figma, Sketch, Adobe XD, Penpot or any design tool work, as do screenshots, as long as the image shows one screen.",
            ]),
            new("best", "Which designs convert best?",
            [
                "Flat interface designs convert best: forms, sign-in and registration pages, settings panels, dashboards, tables and landing sections.",
                "Export at 1x and as PNG: JPEG compression adds noise that lowers the score. Large photographs, hand-drawn sketches, heavy textures and text over images lower fidelity.",
            ]),
            new("package", "What do I receive?",
            [
                "A zip file by email with index.html, its stylesheet, the fonts and Bootstrap it uses, any image crops from your mock-up, and the fidelity report showing where the page still differs. You can also download it from your result page.",
                "The page needs no build step and no JavaScript framework: open index.html in a browser, or copy the markup into your project.",
            ]),
            new("responsive", "Is the HTML responsive?",
            [
                "Yes. Layout is expressed with Bootstrap's grid and flex utilities rather than fixed positions wherever the design allows, so the page reflows on smaller screens. Fidelity is measured at your mock-up's own width.",
            ]),
            new("time", "How long does a conversion take?",
            [
                "Usually well under a minute. A typical 1280 × 800 mock-up takes about ten seconds; large or detailed images take longer. The page shows the progress while you wait.",
            ]),
            new("payment-methods", "How can I pay?",
            [
                $"Payments are processed by Razorpay. International cards are accepted and charged in {pricing.Currency}.{Regional(pricing)} We never see or store your card details.",
            ]),
            new("privacy", "What happens to my mock-up?",
            [
                $"Your image and its conversion are available from your private result page for {storage.RetentionDays} days and then deleted from the conversion server. A private archive copy is kept in secure cloud storage to support you and to improve the converter.",
                "The result page's address is a long random key: only people you share it with can open it, and it is never listed by search engines.",
            ]),
        ];
    }
}
