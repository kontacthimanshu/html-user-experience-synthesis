namespace Uxc.Generation.Html.Tests;

/// <summary>
/// <see cref="LabelElementPolicy"/> (tasks.md T191; FR-215, FR-216): the only code path that creates a <c>&lt;label&gt;</c>, always
/// with a <c>for</c>; any other construction is refused, and a label whose <c>for</c> names no form control in the page is found
/// (and refused by the document builder).
/// </summary>
public sealed class LabelElementPolicyTests
{
    [Fact]
    public void A_label_is_created_only_by_the_policy_and_always_with_a_for()
    {
        Assert.Throws<ArgumentException>(() => new HtmlElement("label", [new("for", "x")]));
        Assert.Throws<ArgumentException>(() => LabelElementPolicy.Label(" ", [], []));
        Assert.Throws<ArgumentException>(() => LabelElementPolicy.Label("x", [new("for", "y")], []));

        HtmlElement label = LabelElementPolicy.Label("sem-00009", [new("class", "form-label")], [new HtmlText("Email")]);
        Assert.Equal("<label for=\"sem-00009\" class=\"form-label\">Email</label>\n", HtmlEmitter.Fragment(label));
    }

    [Fact]
    public void A_label_naming_no_form_control_in_the_page_is_unresolved()
    {
        HtmlElement input = new("input", [new("type", "text"), new("id", "sem-00009")]);
        HtmlElement heading = new("h2", [new("id", "sem-00004")], [new HtmlText("Newsletter")]);
        HtmlElement good = LabelElementPolicy.Label("sem-00009", [], [new HtmlText("Email")]);
        HtmlElement dangling = LabelElementPolicy.Label("sem-00010", [], [new HtmlText("Phone")]);
        HtmlElement notAControl = LabelElementPolicy.Label("sem-00004", [], [new HtmlText("Newsletter")]);

        Assert.Empty(LabelElementPolicy.Unresolved([new HtmlElement("div", [], [good, input])]));
        Assert.Equal(["sem-00010", "sem-00004"], LabelElementPolicy.Unresolved([new HtmlElement("div", [], [good, input, dangling, heading, notAControl])]));
    }
}
