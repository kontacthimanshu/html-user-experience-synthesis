"""The US9 synthetic goldens (tasks.md T154): typography and mixed-media-card.

Same three steps and the same layout model as the US4–US8 goldens (us4_goldens.py):

  python tools/golden/us9_goldens.py html     # writes each golden's fixture.html (and copies its assets)
  uxc golden render tests/golden/synthetic/<name>/fixture.html --out tests/golden/synthetic/<name>/mockup.png
  python tools/golden/us9_goldens.py expect   # measures mockup.png, writes expected.json

typography sets text in the vendored Inter (self-hosted from the golden's assets/, so the render needs no system font) at a
heading scale, a label above its field, body text, a row of three weights and a letter-spaced line — each recording the
style it was set in — plus one line in Courier New, a face that is not vendored: font inference must record a substitution.

mixed-media-card is a card holding a photograph, a circular avatar, a stroke icon, a heading, body text, a name and a primary
button: the media must be told apart (Image, Avatar, Icon) and kept as exact pixels, the text recognised.
"""
import os
import shutil
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import BLUE, ROOT, SYN, TEXT, Golden, run  # noqa: E402

INTER = "Inter, sans-serif"
FONTS = os.path.join(ROOT, 'vendor', 'fonts', 'inter')
PHOTO = os.path.join(SYN, 'desktop-mixed', 'assets', 'photo.png')   # the procedural landscape (make-photo.py), 360x240


def inner(g, id_, dx, dy):
    """A scan-only region inside a control (dropped from the fixture): inset by dx, dy on every side."""
    n = g.nodes[id_]
    g.el(f'{id_}-inner', id_, n['x'] + dx, n['y'] + dy, n['w'] - 2 * dx, n['h'] - 2 * dy)


def styled(g, id_, x, y, w, size, line, text, weight, family=INTER, extra='', color=TEXT):
    return g.el(id_, None, x, y, w, line, f"font: {weight} {size}px/{line}px {family}; color: {color};{(' ' + extra) if extra else ''}", text)


# ======================================================================================================================
def typography():
    g = Golden('typography', 'T154', '#ffffff')
    g.assets = [(os.path.join(FONTS, f'inter-latin-{w}-normal.woff2'), f'inter-latin-{w}-normal.woff2') for w in (400, 600, 700)] + [(os.path.join(FONTS, 'LICENSE'), 'LICENSE-inter')]
    g.css += [f"@font-face {{ font-family: 'Inter'; font-style: normal; font-weight: {w}; src: url(assets/inter-latin-{w}-normal.woff2) format('woff2'); }}" for w in (400, 600, 700)]

    scale = [('h1', 'Typography specimen', 40, 48, 700, 64), ('h2', 'Section heading', 28, 36, 600, 136), ('h3', 'Subsection title', 20, 28, 600, 196)]
    for id_, text, size, line, weight, top in scale:
        styled(g, id_, 120, top, 700, size, line, text, weight)
    styled(g, 'label-email', 120, 252, 300, 14, 20, 'Email address', 600)
    g.el('email', None, 120, 278, 360, 40, f'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 400 16px/38px {INTER}; color: {TEXT};', 'ada@example.com')
    inner(g, 'email', 8, 4)
    styled(g, 'body', 120, 344, 760, 16, 26, 'Body text is set at sixteen pixels with a twenty-six pixel line height,<br>so that two lines read comfortably.', 400, extra='white-space: normal;')
    g.nodes['body']['h'] = 52
    for i, (weight, label) in enumerate([(400, 'Regular 400'), (600, 'Semibold 600'), (700, 'Bold 700')]):
        styled(g, f'weight-{weight}', 120 + i * 200, 424, 180, 18, 26, label, weight)
    styled(g, 'spaced', 120, 476, 600, 14, 20, 'LETTER SPACED CAPITALS', 600, extra='letter-spacing: 3px;')
    styled(g, 'typed', 120, 524, 700, 18, 26, 'Set in a typeface uxc does not ship', 400, family="'Courier New', monospace")

    style = lambda size, weight, **k: dict(fontFamily='Inter', fontSize=size, fontWeight=weight, **k)
    g.text_item('h1', 'Heading', 'Typography specimen', 'US1', style=style(40, 700), headingLevel=1)
    g.text_item('h2', 'Heading', 'Section heading', 'US1', style=style(28, 600), headingLevel=2)
    g.text_item('h3', 'Heading', 'Subsection title', 'US1', style=style(20, 600), headingLevel=3)
    g.text_item('label-email', 'Label', 'Email address', 'US1', labelFor='email', style=style(14, 600))
    g.control('email', 'TextInput', 'US1', 'ada@example.com', ink='email-inner', ink_field='valueBox', style=style(16, 400))
    g.text_item('body', 'Paragraph', 'Body text is set at sixteen pixels with a twenty-six pixel line height,\nso that two lines read comfortably.', 'US1',
                style=style(16, 400, lineHeight=26), lines=2)
    for weight, label in [(400, 'Regular 400'), (600, 'Semibold 600'), (700, 'Bold 700')]:
        g.text_item(f'weight-{weight}', 'Paragraph', label, 'US9', style=style(18, weight))
    g.text_item('spaced', 'Paragraph', 'LETTER SPACED CAPITALS', 'US9', style=style(14, 600, letterSpacing=3))
    g.text_item('typed', 'Paragraph', 'Set in a typeface uxc does not ship', 'US9',
                style=dict(fontFamily='Courier New', fontSize=18, fontWeight=400), fontAvailable=False,
                evidence=['monospaced serif glyphs: no vendored family matches; the substitution must be recorded'])
    g.container('page', 'Page', ['h1', 'h2', 'h3', 'label-email', 'email', 'body', 'weight-400', 'weight-600', 'weight-700', 'spaced', 'typed'], 'US1',
                box=dict(x=0, y=0, width=1280, height=800))
    g.comment = '''    Synthetic golden "typography" (tasks.md T154; spec US9 Detect Text, Fonts, Images, and Icons; quickstart Scenario D). Inter,
    self-hosted from assets/ (copies of vendor/fonts/inter, OFL), at a heading scale (40/700, 28/600, 20/600), a 14/600 label
    above a field holding a 16/400 value, two lines of 16/26 body text, a row of 400, 600 and 700 weights at 18 px, a 14/600
    line letter-spaced by 3 px, and one 18 px line in Courier New — not a vendored face, so font inference must record a
    substitution. Plain styled blocks on whole CSS px. Rendered once with `uxc golden render` and committed.'''
    return g


def mixed_media_card():
    g = Golden('mixed-media-card', 'T154', '#f4f6f8')
    # The heart is the Bootstrap Icons glyph bi-heart (U+F417), self-hosted from assets/ (a copy of the vendored font, MIT), so
    # the icon is one uxc can reproduce: substitution must find it (T160). A hand-drawn look-alike would rightly keep its crop.
    g.assets = [(PHOTO, 'photo.png'), (os.path.join(ROOT, 'vendor', 'bootstrap-icons', 'fonts', 'bootstrap-icons.woff2'), 'bootstrap-icons.woff2'),
                (os.path.join(ROOT, 'vendor', 'bootstrap-icons', 'LICENSE'), 'LICENSE-bootstrap-icons')]
    g.css += ["@font-face { font-family: 'bootstrap-icons'; src: url(assets/bootstrap-icons.woff2) format('woff2'); }"]
    g.el('card', None, 440, 120, 400, 560, 'background: #ffffff; border: 1px solid #dee2e6; border-radius: 12px;', border=1)
    g.el('photo', 'card', 460, 140, 360, 240, "background: url(assets/photo.png) no-repeat 0 0 / 360px 240px; border-radius: 8px;")
    g.el('avatar', 'card', 460, 400, 56, 56, "background: url(assets/photo.png) no-repeat -230px -100px / 360px 240px; border-radius: 50%;")
    g.el('name', 'card', 532, 408, 220, 22, f'font: 600 16px/22px Arial, Helvetica, sans-serif; color: {TEXT};', 'Ada Lovelace')
    g.el('when', 'card', 532, 432, 220, 18, 'font: 400 13px/18px Arial, Helvetica, sans-serif; color: #6c757d;', 'Posted 2 days ago')
    g.el('icon', 'card', 796, 416, 24, 24, "font: 400 24px/1 'bootstrap-icons'; color: #dc3545;", '&#xf417;')
    g.el('title', 'card', 460, 476, 360, 30, f'font: 700 22px/30px Arial, Helvetica, sans-serif; color: {TEXT};', 'Mountain retreat')
    g.el('text', 'card', 460, 512, 360, 44, f'font: 400 15px/22px Arial, Helvetica, sans-serif; color: #495057; white-space: normal;',
         'Two nights by the lake, breakfast<br>and a guided walk included.')
    btn = 'border-radius: 6px; text-align: center; font: 600 15px/40px Arial, Helvetica, sans-serif;'
    g.el('book', 'card', 460, 616, 140, 40, f'background: {BLUE}; border: 1px solid {BLUE}; color: #ffffff; ' + btn, 'Book now', tag='button')
    inner(g, 'book', 8, 6)
    g.css += ['button { padding: 0; }']

    g.control('photo', 'Image', 'US9', role='photograph', evidence=['thousands of colours, smooth gradients and grain'])
    g.control('avatar', 'Avatar', 'US9', evidence=['small circular photographic crop beside a name'])
    g.control('icon', 'Icon', 'US9', evidence=['24 px Bootstrap Icons heart (bi-heart), no text'], substitutable=True)
    g.text_item('name', 'Label', 'Ada Lovelace', 'US9', role='author-name')
    g.text_item('when', 'Paragraph', 'Posted 2 days ago', 'US9')
    g.text_item('title', 'Heading', 'Mountain retreat', 'US1')
    g.text_item('text', 'Paragraph', 'Two nights by the lake, breakfast\nand a guided walk included.', 'US1', lines=2)
    g.control('book', 'Button', 'US1', 'Book now', ink='book-inner', ink_field='textBox', variant='primary')
    g.container('page', 'Page', ['card'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('card', 'Card', ['photo', 'avatar', 'name', 'when', 'icon', 'title', 'text', 'book'], 'US4')
    g.comment = '''    Synthetic golden "mixed-media-card" (tasks.md T154; spec US9 scenarios on images, avatars and icons). A white card on a
    light page holding a 360x240 photograph (the procedural landscape of desktop-mixed, assets/photo.png), a 56 px circular
    avatar cropped from the same picture beside a name and a muted date, a 24 px red heart icon (the Bootstrap Icons glyph
    bi-heart, from a self-hosted copy of the vendored font), a heading, two lines of body text and a primary button. Media are
    background images and a font glyph, so the render has exact pixels. Rendered once with `uxc golden render` and committed; expected.json text boxes are measured from it.'''
    return g


GOLDENS = [typography, mixed_media_card]

REVIEW = {
    'typography': 'To confirm: the three headings (levels 1-3), the label linked to its field, the body paragraph of two lines, the three weights, '
                  'the letter-spaced line, and the Courier New line as text whose font is not vendored (a recorded substitution), each with its style.',
    'mixed-media-card': 'To confirm: the photograph as an Image, the circular crop as an Avatar, the heart as a substitutable Icon, the text items, '
                        'the primary Button and the Card holding them all.',
}


def copy_assets(goldens):
    for make in goldens:
        g = make()
        d = os.path.join(SYN, g.name, 'assets')
        os.makedirs(d, exist_ok=True)
        for source, name in getattr(g, 'assets', []):
            shutil.copyfile(source, os.path.join(d, name))


if __name__ == '__main__':
    if sys.argv[1] == 'html':
        copy_assets(GOLDENS)
    run(sys.argv[1], GOLDENS, REVIEW, 'T154', 'US9 Detect Text, Fonts, Images, and Icons')
