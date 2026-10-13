using System.Text;
using System.Text.Encodings.Web;

namespace Uxc.Generation.Html;

/// <summary>
/// Serialises a typed HTML tree (tasks.md T070). Every text and attribute value goes through
/// <see cref="HtmlEncoder.Default"/> (FR-206), so markup can only come from the tree's structure.
/// </summary>
/// <remarks>
/// The output is deterministic and diff-friendly: <c>&lt;!doctype html&gt;</c>, two-space indentation, LF line endings,
/// attributes in the order given, double-quoted values, boolean attributes as a bare name, and a final newline. An
/// element whose children are all text is written on one line (whitespace inside it is the text's own); any other
/// element puts each child on its own line. Non-ASCII characters are written as numeric character references by the
/// encoder, so the bytes do not depend on a file encoding.
/// </remarks>
public static class HtmlEmitter
{
    private const string Indent = "  ";

    /// <summary>The document: the doctype and <paramref name="root"/> (normally <c>&lt;html&gt;</c>).</summary>
    public static string Document(HtmlElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        StringBuilder output = new("<!doctype html>\n");
        Write(output, root, 0);
        return output.ToString();
    }

    /// <summary>A fragment: <paramref name="node"/> at indentation level 0, with a final newline.</summary>
    public static string Fragment(HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        StringBuilder output = new();
        Write(output, node, 0);
        return output.ToString();
    }

    private static void Write(StringBuilder output, HtmlNode node, int depth)
    {
        for (int i = 0; i < depth; i++)
        {
            output.Append(Indent);
        }

        switch (node)
        {
            case HtmlText text:
                output.Append(HtmlEncoder.Default.Encode(text.Value)).Append('\n');
                break;

            case HtmlElement element:
                StartTag(output, element);
                if (element.IsVoid)
                {
                    output.Append('\n');
                }
                else if (element.Children.All(c => c is HtmlText))
                {
                    foreach (HtmlText text in element.Children.Cast<HtmlText>())
                    {
                        output.Append(HtmlEncoder.Default.Encode(text.Value));
                    }

                    output.Append("</").Append(element.Name).Append(">\n");
                }
                else
                {
                    output.Append('\n');
                    foreach (HtmlNode child in element.Children)
                    {
                        Write(output, child, depth + 1);
                    }

                    for (int i = 0; i < depth; i++)
                    {
                        output.Append(Indent);
                    }

                    output.Append("</").Append(element.Name).Append(">\n");
                }

                break;

            default:
                throw new ArgumentException($"Unknown node type {node.GetType().Name}.", nameof(node));
        }
    }

    private static void StartTag(StringBuilder output, HtmlElement element)
    {
        output.Append('<').Append(element.Name);
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            output.Append(' ').Append(attribute.Name);
            if (attribute.Value is string value)
            {
                output.Append("=\"").Append(HtmlEncoder.Default.Encode(value)).Append('"');
            }
        }

        output.Append('>');
    }
}
