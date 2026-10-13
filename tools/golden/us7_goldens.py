"""The US7 synthetic goldens (tasks.md T129): responsive-two-column and custom-designed-form.

Same three steps and the same layout model as the US4–US6 goldens (us4_goldens.py):

  python tools/golden/us7_goldens.py html     # writes tests/golden/synthetic/<name>/fixture.html
  uxc golden render tests/golden/synthetic/<name>/fixture.html --out tests/golden/synthetic/<name>/mockup.png
  python tools/golden/us7_goldens.py expect   # measures mockup.png, writes expected.json

responsive-two-column is a Bootstrap-like form whose two equal fields sit side by side (they must become col-12 col-md-6 and
stack below md). custom-designed-form draws a form in a visual language Bootstrap does not have (serif type, warm colours,
pill radii, 2 px borders): each of its controls records its PXR `style` (fill, border colour and width, radius, text colour),
which the generated uxc.css must reproduce over Bootstrap's defaults (US7 scenario 5).
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import BLUE, FONT, MUTED, TEXT, Golden, run, text_div  # noqa: E402

FIELD = 'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/36px ' + FONT + '; color: ' + TEXT + ';'


def inner(g, id_, dx, dy, right=None, bottom=None):
    """A scan-only region inside a control (dropped from the fixture): inset by dx, dy (and right, bottom when given)."""
    n = g.nodes[id_]
    r = dx if right is None else right
    b = dy if bottom is None else bottom
    g.el(f'{id_}-inner', id_, n['x'] + dx, n['y'] + dy, n['w'] - dx - r, n['h'] - dy - b)


# ======================================================================================================================
def responsive_two_column():
    g = Golden('responsive-two-column', 'T129', '#ffffff')
    g.css += ['textarea { resize: both; overflow: auto; white-space: pre-wrap; }']
    text_div(g, 'title', None, 80, 56, 500, 24, 28, 'Contact us', 700)

    # Two equal fields side by side (420 px each, 24 px apart): one row of two equal columns.
    g.el('names', None, 80, 112, 864, 62)
    pairs = [('first', 'First name', 'Ada', 80), ('last', 'Last name', 'Lovelace', 524)]
    for key, label, value, x in pairs:
        g.el(f'group-{key}', 'names', x, 112, 420, 62)
        text_div(g, f'label-{key}', f'group-{key}', x, 112, 240, 14, 18, label, 600)
        g.el(key, f'group-{key}', x, 136, 420, 38, FIELD, value)
        inner(g, key, 8, 4)

    # A full-width message area and a button under it.
    g.el('group-message', None, 80, 198, 864, 134)
    text_div(g, 'label-message', 'group-message', 80, 198, 240, 14, 18, 'Message', 600)
    g.el('message', 'group-message', 80, 222, 864, 110,
         'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 8px 12px; font: 15px/20px ' + FONT + '; color: ' + TEXT + ';',
         'I would like to hear more about the\nAnalytical Engine.', tag='textarea')
    inner(g, 'message', 8, 4, right=32, bottom=24)   # clear of the resize grip
    btn = 'border-radius: 6px; text-align: center; font: 600 15px/36px ' + FONT + ';'
    g.el('send', None, 80, 356, 120, 38, f'background: {BLUE}; border: 1px solid {BLUE}; color: #ffffff; ' + btn, 'Send', tag='button')
    inner(g, 'send', 8, 4)
    g.css += ['button { padding: 0; }']

    g.text_item('title', 'Heading', 'Contact us', 'US1')
    for key, label, value, _ in pairs:
        g.text_item(f'label-{key}', 'Label', label, 'US1', labelFor=key)
        g.control(key, 'TextInput', 'US1', value, ink=f'{key}-inner', ink_field='valueBox')
    g.text_item('label-message', 'Label', 'Message', 'US1', labelFor='message')
    g.control('message', 'TextArea', 'US2', 'I would like to hear more about the\nAnalytical Engine.', ink='message-inner', ink_field='valueBox',
              evidence=['two text lines', 'resize grip bottom-right', 'label above'])
    g.control('send', 'Button', 'US1', 'Send', ink='send-inner', ink_field='textBox', variant='primary')

    g.container('page', 'Page', ['title', 'names', 'group-message', 'send'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('names', 'Row', ['group-first', 'group-last'], 'US5', evidence=['two equal 420 px groups on one row, 24 px apart'])
    for key in ('first', 'last'):
        g.container(f'group-{key}', 'FormGroup', [f'label-{key}', key], 'US4', box=False)
    g.container('group-message', 'FormGroup', ['label-message', 'message'], 'US4', box=False)
    g.layouts += [
        dict(container='names', kind='HorizontalLayout', equalColumns=True, responsive='col-12 col-md-6',
             evidence=['two children of equal width and height on one row: they stack below md'], assertFrom='US7'),
        dict(container='page', kind='VerticalLayout', children=['title', 'names', 'group-message', 'send'], assertFrom='US5'),
    ]
    g.comment = '''    Synthetic golden "responsive-two-column" (tasks.md T129; spec US7 Generate Semantic Bootstrap-Based HTML, independent
    test). A heading; two equal labelled text fields side by side (First name | Last name, 420 px each, 24 px apart), which
    must become col-12 col-md-6 and stack at a 600 px viewport; a full-width labelled textarea (two lines, with the
    browser's resize grip) and a primary button. Plain styled blocks on whole CSS px; the textarea is a real textarea for
    its grip. Rendered once with `uxc golden render` and committed; expected.json text boxes are measured from that render.'''
    return g


def custom_designed_form():
    g = Golden('custom-designed-form', 'T129', '#fdf6ec')
    serif = "Georgia, 'Times New Roman', serif"   # single quotes: it goes inside style="..." attributes
    ink, accent, field_fill, field_border, button_fill = '#3b2a1a', '#c97b3a', '#fffaf2', '#c97b3a', '#2f6f5e'
    g.el('card', None, 360, 96, 560, 520, f'background: #ffffff; border: 2px solid #ead8c0; border-radius: 24px;', border=2)
    g.el('title', 'card', 408, 144, 464, 40, f'font: 400 32px/40px {serif}; color: {ink};', 'Join the guild')
    g.el('subtitle', 'card', 408, 192, 464, 22, f'font: italic 16px/22px {serif}; color: {accent};', 'Makers, menders and tinkerers welcome')
    field = f'background: {field_fill}; border: 2px solid {field_border}; border-radius: 22px; padding: 0 20px; font: 17px/40px {serif}; color: {ink};'
    fields = [('name', 'Your name', 'Ada Lovelace', 248), ('craft', 'Your craft', 'Engines and looms', 352)]
    for key, label, value, top in fields:
        g.el(f'label-{key}', 'card', 408, top, 300, 22, f'font: 700 15px/22px {serif}; color: {ink}; letter-spacing: 0.5px;', label)
        g.el(key, 'card', 408, top + 30, 464, 44, field, value)
        inner(g, key, 18, 3)   # inside the pill's curve, above the ascenders
    g.el('join', 'card', 408, 480, 200, 48,
         f'background: {button_fill}; border: 0; border-radius: 24px; color: #ffffff; text-align: center; font: 700 16px/48px {serif}; letter-spacing: 2px;',
         'JOIN NOW', tag='button')
    inner(g, 'join', 24, 8)
    g.css += ['button { padding: 0; }']

    style_field = {'fill': field_fill, 'border': field_border, 'borderWidth': 2, 'radius': 22, 'color': ink}
    g.text_item('title', 'Heading', 'Join the guild', 'US1', style={'color': ink, 'fontFamily': 'serif'})
    g.text_item('subtitle', 'Paragraph', 'Makers, menders and tinkerers welcome', 'US1', style={'color': accent})
    for key, label, value, _ in fields:
        g.text_item(f'label-{key}', 'Label', label, 'US1', labelFor=key)
        g.control(key, 'TextInput', 'US1', value, ink=f'{key}-inner', ink_field='valueBox', style=style_field)
    g.control('join', 'Button', 'US1', 'JOIN NOW', ink='join-inner', ink_field='textBox',
              style={'fill': button_fill, 'borderWidth': 0, 'radius': 24, 'color': '#ffffff'})

    g.container('page', 'Page', ['card'], 'US1', box=dict(x=0, y=0, width=1280, height=800), style={'fill': '#fdf6ec'})
    g.container('card', 'Card', ['title', 'subtitle', 'label-name', 'name', 'label-craft', 'craft', 'join'], 'US4',
                style={'fill': '#ffffff', 'border': '#ead8c0', 'borderWidth': 2, 'radius': 24})
    g.layouts += [dict(container='card', kind='VerticalLayout', assertFrom='US5')]
    g.comment = '''    Synthetic golden "custom-designed-form" (tasks.md T129; spec US7 scenario 5: Bootstrap's defaults differ from the source,
    and the generated CSS must override them). A form in a visual language Bootstrap does not have: a cream page, a white
    card with a 2 px warm border and 24 px radius, serif type in brown, pill-shaped fields (22 px radius, 2 px #c97b3a
    border, #fffaf2 fill) and a dark green pill button with spaced capitals. Each control records its PXR style. Plain
    styled blocks on whole CSS px. Rendered once with `uxc golden render` and committed; text boxes measured from it.'''
    return g


def hostile_text():
    """Text that would be executable if it were emitted raw (T132; FR-205–FR-207, SC-022)."""
    g = Golden('hostile-text', 'T132', '#ffffff')
    g.css += ['button { padding: 0; }']
    text_div(g, 'title', None, 80, 56, 600, 24, 28, 'Security check', 700)
    # Rendered literally: the fixture escapes them, so the mock-up shows the characters.
    text_div(g, 'script-text', None, 80, 112, 700, 16, 22, '&lt;script&gt;alert(1)&lt;/script&gt;', 400)
    text_div(g, 'url-text', None, 80, 148, 700, 16, 22, 'javascript:alert(4)', 400, BLUE)
    text_div(g, 'label-quote', None, 80, 196, 300, 14, 18, 'Nickname', 600)
    g.el('quote', None, 80, 220, 420, 38, FIELD, '&quot; onfocus=&quot;alert(3)')
    inner(g, 'quote', 8, 4)
    btn = 'border-radius: 6px; text-align: center; font: 600 15px/36px ' + FONT + ';'
    g.el('handler', None, 80, 282, 220, 38, f'background: {BLUE}; border: 1px solid {BLUE}; color: #ffffff; ' + btn, 'onclick=alert(2)', tag='button')
    inner(g, 'handler', 8, 4)

    g.text_item('title', 'Heading', 'Security check', 'US1')
    g.text_item('script-text', 'Paragraph', '<script>alert(1)</script>', 'US7', hostile=True)
    g.text_item('url-text', 'Paragraph', 'javascript:alert(4)', 'US7', hostile=True)
    g.text_item('label-quote', 'Label', 'Nickname', 'US1', labelFor='quote')
    g.control('quote', 'TextInput', 'US7', '" onfocus="alert(3)', ink='quote-inner', ink_field='valueBox', hostile=True)
    g.control('handler', 'Button', 'US7', 'onclick=alert(2)', ink='handler-inner', ink_field='textBox', variant='primary', hostile=True)
    g.container('page', 'Page', ['title', 'script-text', 'url-text', 'label-quote', 'quote', 'handler'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.comment = '''    Synthetic golden "hostile-text" (tasks.md T132; FR-205–FR-207, SC-022: generated output is never executable). Text that
    would run if emitted raw: a paragraph reading <script>alert(1)</script>, a blue line reading javascript:alert(4), a text
    field whose value reads " onfocus="alert(3) (an attribute break-out), and a button captioned onclick=alert(2). The
    fixture escapes them, so the mock-up shows the characters; overrides.json supplies the exact strings as text overrides
    (OCR is not trusted to read angle brackets), and the output must carry them encoded, with nothing executable.'''
    return g


GOLDENS = [responsive_two_column, custom_designed_form, hostile_text]

REVIEW = {
    'hostile-text': 'To confirm: the four hostile strings as the texts of a Paragraph, a Paragraph (blue line), a TextInput value and a Button caption; they are test data for encoding, not behaviour.',
    'responsive-two-column': 'To confirm: the two side-by-side fields as one Row of two FormGroups with a HorizontalLayout of equal columns (col-12 col-md-6, stacking below md), the message box as a TextArea, and Send as a primary Button.',
    'custom-designed-form': 'To confirm: the card as a Card, the pill fields as TextInputs and the pill as a Button, and each item\'s recorded style (fills, border colours and widths, radii, text colours) as what uxc.css must reproduce over Bootstrap\'s defaults.',
}


if __name__ == '__main__':
    run(sys.argv[1], GOLDENS, REVIEW, 'T129', 'US7 Generate Semantic Bootstrap-Based HTML')
