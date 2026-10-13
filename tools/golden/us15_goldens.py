"""The US15 synthetic golden (tasks.md T181): styled-text-gallery.

Same three steps and the same layout model as the US4–US13 goldens (us4_goldens.py):

  python tools/golden/us15_goldens.py html     # writes tests/golden/synthetic/styled-text-gallery/fixture.html
  uxc golden render tests/golden/synthetic/styled-text-gallery/fixture.html --out tests/golden/synthetic/styled-text-gallery/mockup.png
  python tools/golden/us15_goldens.py expect   # measures mockup.png, writes expected.json

Styled non-interactive text next to look-alike controls (spec US15, FR-210–FR-217): tag chips and a dismissible chip in a
card, an uppercase eyebrow above the card's heading, a struck-through price beside a sale price, an underlined
link-coloured caption that is not a link, a corner ribbon rotated 45°, and in the card footer a real "Approve" button styled
exactly like the table's "Approved" status pill; a table whose status column holds pills; a text-shadowed hero title, a
low-contrast watermark, a gradient-filled heading, outlined text and vertical sidebar text. Each styled item records its
semantic type and the text effects the render must keep (`textEffects`), the watermark that it is hidden from assistive
technology, and the chip's dismiss glyph that it is the chip's only button.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import BLUE, FONT, MUTED, TEXT, Golden, run, text_div  # noqa: E402

# One pill style shared by the "Approved" status pill and the real "Approve" button (identical shape and colour).
PILL = f'border-radius: 14px; text-align: center; font: 600 13px/28px {FONT};'
APPROVED = 'background: #d1e7dd; color: #0f5132; ' + PILL
STATUS = {'Approved': APPROVED, 'Pending': 'background: #fff3cd; color: #664d03; ' + PILL,
          'Archived': 'background: #e2e3e5; color: #41464b; ' + PILL}
TAG = f'background: #e7f1ff; color: #0a58ca; border-radius: 12px; text-align: center; font: 500 13px/24px {FONT};'


def scan(g, id_, parent, x, y, w, h):
    """A scan-only region (an empty, unstyled div): where the expected text's ink is measured."""
    g.el(id_, parent, x, y, w, h)


def inner(g, id_, dx, dy):
    """A scan-only region inside a pill, clear of its rounded corners: `<id>-inner`, inset by dx, dy on every side."""
    n = g.nodes[id_]
    scan(g, f'{id_}-inner', id_, n['x'] + dx, n['y'] + dy, n['w'] - 2 * dx, n['h'] - 2 * dy)


def styled_text_gallery():
    g = Golden('styled-text-gallery', 'T181', '#ffffff')
    g.css += ['button { padding: 0; border: 0; }', '#card { overflow: hidden; }']

    # Vertical sidebar text, and the text-shadowed hero title with the watermark to its right.
    g.el('sidebar-text', None, 28, 120, 28, 200,
         f'writing-mode: vertical-rl; font: 600 15px/28px {FONT}; color: {MUTED}; text-align: center;', 'Collections')
    g.el('hero', None, 96, 28, 620, 56,
         f'font: 700 40px/56px {FONT}; color: {TEXT}; text-shadow: 2px 2px 4px rgba(0, 0, 0, 0.35);', 'Welcome back')
    g.el('watermark', None, 760, 24, 480, 150, f'font: 700 120px/150px {FONT}; color: #eef0f2; text-align: center;', 'DRAFT')

    # The card: eyebrow, heading, tags, a dismissible chip, prices, caption, footer button, and a corner ribbon.
    cx, cy, cw, ch = 96, 112, 540, 300
    g.el('card', None, cx, cy, cw, ch, 'background: #ffffff; border: 1px solid #dee2e6; border-radius: 8px;', border=1)
    g.el('eyebrow', 'card', cx + 24, cy + 24, 240, 16,
         f'font: 600 12px/16px {FONT}; color: {MUTED}; letter-spacing: 1.5px; text-transform: uppercase;', 'Featured')
    text_div(g, 'heading', 'card', cx + 24, cy + 44, 400, 22, 28, 'Summer collection', 700)
    tags = [('tag-design', 'Design', 72), ('tag-research', 'Research', 84), ('tag-remote', 'Remote', 76)]
    x = cx + 24
    for id_, text, w in tags:
        g.el(id_, 'card', x, cy + 88, w, 24, TAG, text)
        inner(g, id_, 10, 2)
        x += w + 8
    # The dismissible chip: the chip, its text, and a separate dismiss glyph (the only interactive part).
    g.el('chip', 'card', cx + 24, cy + 124, 92, 24, 'background: #e7f1ff; border-radius: 12px;')
    g.el('chip-text', 'chip', cx + 36, cy + 124, 48, 24, f'font: 500 13px/24px {FONT}; color: #0a58ca;', 'Berlin')
    scan(g, 'chip-text-inner', 'chip', cx + 32, cy + 126, 54, 20)   # clear of the rounded ends and the glyph
    g.el('chip-dismiss', 'chip', cx + 90, cy + 128, 16, 16,
         f'font: 700 14px/16px {FONT}; color: #0a58ca; text-align: center; background: transparent;', '&#215;', tag='button')
    g.el('old-price', 'card', cx + 24, cy + 166, 48, 24, f'font: 400 16px/24px {FONT}; color: {MUTED}; text-decoration: line-through;', '$120')
    g.el('sale-price', 'card', cx + 80, cy + 164, 60, 28, f'font: 700 20px/28px {FONT}; color: #dc3545;', '$89')
    g.el('caption', 'card', cx + 24, cy + 204, 260, 18, f'font: 400 13px/18px {FONT}; color: {BLUE}; text-decoration: underline;',
         'Terms apply to all bookings')
    g.el('footer-rule', 'card', cx + 1, cy + 240, cw - 2, 1, 'background: #dee2e6;')
    g.el('approve', 'card', cx + 24, cy + 256, 88, 28, APPROVED, 'Approve', tag='button')
    inner(g, 'approve', 12, 3)
    # The ribbon: a red band rotated 45° across the card's top-right corner (clipped by the card).
    g.el('ribbon', 'card', cx + cw - 104, cy + 22, 140, 26,
         f'background: #dc3545; color: #ffffff; font: 700 12px/26px {FONT}; text-align: center; transform: rotate(45deg);', 'NEW')

    # The table: a header row and three orders, the status column holding pills.
    tx, ty, tw = 96, 440, 540
    g.el('orders', None, tx, ty, tw, 168, 'background: #ffffff; border: 1px solid #dee2e6; border-radius: 8px;', border=1)
    cols = [('Order', 16), ('Customer', 136), ('Status', 380)]
    for name, dx in cols:
        text_div(g, f'th-{name.lower()}', 'orders', tx + dx, ty + 12, 160, 13, 20, name, 700, MUTED)
    g.el('orders-rule', 'orders', tx + 1, ty + 40, tw - 2, 1, 'background: #dee2e6;')
    rows = [('1042', 'Ada Lovelace', 'Approved'), ('1043', 'Alan Turing', 'Pending'), ('1044', 'Grace Hopper', 'Archived')]
    for i, (order, customer, status) in enumerate(rows):
        y = ty + 52 + i * 38
        text_div(g, f'order-{order}', 'orders', tx + 16, y + 4, 100, 14, 20, f'#{order}')
        text_div(g, f'customer-{order}', 'orders', tx + 136, y + 4, 200, 14, 20, customer)
        g.el(f'status-{order}', 'orders', tx + 380, y, 88, 28, STATUS[status], status)
        inner(g, f'status-{order}', 12, 3)

    # Right column: a gradient-filled heading and outlined text.
    g.el('gradient', None, 700, 232, 280, 56,
         f'font: 700 44px/56px {FONT}; background: linear-gradient(90deg, #6f42c1, #d63384); '
         '-webkit-background-clip: text; background-clip: text; color: transparent;', 'Gradient title')
    g.el('outlined', None, 700, 316, 520, 64, f'font: 800 52px/64px {FONT}; color: transparent; -webkit-text-stroke: 2px {TEXT};', 'Outlined')

    # A newsletter form: a section heading directly above an unlabelled input (it must not become the input's label), and
    # a Subscribe button.
    text_div(g, 'newsletter', None, 700, 432, 360, 20, 26, 'Newsletter', 700)
    g.el('newsletter-email', None, 700, 466, 360, 38,
         f'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/36px {FONT}; color: {MUTED};',
         'you@example.com')
    scan(g, 'newsletter-email-inner', 'newsletter-email', 708, 470, 344, 30)
    g.el('subscribe', None, 700, 520, 120, 38, f'background: {BLUE}; color: #ffffff; border-radius: 6px; text-align: center; font: 600 15px/38px {FONT};',
         'Subscribe', tag='button')
    scan(g, 'subscribe-inner', 'subscribe', 708, 524, 104, 30)

    # ---- expectations -------------------------------------------------------------------------------------------------
    g.text_item('hero', 'Heading', 'Welcome back', 'US15', headingLevel=1,
                textEffects={'shadow': {'dx': 2, 'dy': 2, 'blur': 4, 'color': '#00000059'}},
                evidence=['largest text on the page', 'text-shadow 2px 2px 4px'])
    g.text_item('watermark', 'DecorativeText', 'DRAFT', 'US15', ariaHidden=True,
                evidence=['120 px letters at contrast ~1.1:1 on white: decorative, hidden from assistive technology (FR-216)'])
    g.text_item('sidebar-text', 'Paragraph', 'Collections', 'US15', notType=['Label', 'Heading'],
                textEffects={'writingMode': 'vertical-rl'}, evidence=['glyphs stacked top to bottom, rotated 90°'])
    g.text_item('eyebrow', 'EyebrowText', 'FEATURED', 'US15', precedes='heading', textEffects={'uppercase': True},
                evidence=['small spaced capitals directly above the heading; emitted as displayed (FR-217), never a heading'])
    g.text_item('heading', 'Heading', 'Summer collection', 'US1')
    for id_, text, _ in tags:
        g.control(id_, 'Tag', 'US15', text, ink=f'{id_}-inner', ink_field='textBox', interactive=False,
                  style={'fill': '#e7f1ff', 'color': '#0a58ca', 'radius': 12},
                  evidence=['short pill repeated with varied non-action wording in a card body (FR-211)'])
    g.control('chip', 'Tag', 'US15', 'Berlin', ink='chip-text-inner', ink_field='textBox', interactive=False, dismiss='chip-dismiss',
              evidence=['a pill holding a word and a dismiss glyph: the text stays non-interactive (FR-213)'])
    # Its box is the × glyph's ink, measured like bare text (T191): the button's padding is invisible, so no image shows where
    # it ends.
    g.control('chip-dismiss', 'Button', 'US15', ink='chip-dismiss', accessibleName='Remove Berlin', role='dismiss', insideOf='chip',
              evidence=['the × glyph inside the chip: the chip\'s only button, named "Remove Berlin" (FR-213)'])
    g.text_item('old-price', 'Paragraph', '$120', 'US15', textEffects={'decoration': ['line-through']},
                evidence=['a line through the glyphs, beside the sale price'])
    g.text_item('sale-price', 'Paragraph', '$89', 'US15')
    g.text_item('caption', 'Paragraph', 'Terms apply to all bookings', 'US15', notType=['Link', 'Button'],
                textEffects={'decoration': ['underline']},
                evidence=['underlined and link-coloured, but a caption: no link target, emitted as text (FR-210)'])
    g.control('approve', 'Button', 'US15', 'Approve', ink='approve-inner', ink_field='textBox', interactive=True, looksLike='status-1042',
              evidence=['styled exactly like the "Approved" pill, but an action word in the card footer (FR-211)'])
    # The ribbon's box is its visible band (rotated and clipped by the card), measured as the band colour's pixels.
    g.control('ribbon', 'Ribbon', 'US15', 'NEW', overlay=True, interactive=False, textEffects={'rotation': 45},
              evidence=['a band rotated 45° across the card corner: an overlay, the card keeps its flow layout (US15 scenario 7)'])
    g.controls[-1]['_colour'] = ('#dc3545', dict(x=cx + cw - 140, y=cy + 1, width=139, height=139))
    for order, _, status in rows:
        g.control(f'status-{order}', 'StatusLabel', 'US15', status, ink=f'status-{order}-inner', ink_field='textBox', interactive=False,
                  evidence=['pills in the table\'s status column with varied non-action wording (FR-211)'])
    g.text_item('gradient', 'Heading', 'Gradient title', 'US15',
                textEffects={'gradientFill': {'angle': 90, 'stops': ['#6f42c1', '#d63384']}},
                evidence=['glyphs filled with a left-to-right purple-to-pink gradient'])
    g.text_item('outlined', 'Heading', 'Outlined', 'US15', textEffects={'stroke': {'width': 2, 'color': TEXT}},
                evidence=['transparent glyphs with a 2 px dark outline'])

    g.text_item('newsletter', 'Heading', 'Newsletter', 'US15', notLabelFor='newsletter-email',
                evidence=['bold 20 px text directly above the input: it ranks as a section heading, so it is not the label of the input (FR-215)'])
    g.control('newsletter-email', 'TextInput', 'US1', None, ink='newsletter-email-inner', ink_field='valueBox', placeholder='you@example.com',
              label=None, evidence=['a bordered field with placeholder text and no label of its own'])
    g.control('subscribe', 'Button', 'US1', 'Subscribe', ink='subscribe-inner', ink_field='textBox', variant='primary')

    g.container('page', 'Page', ['sidebar-text', 'hero', 'watermark', 'card', 'orders', 'gradient', 'outlined', 'newsletter',
                                 'newsletter-email', 'subscribe'], 'US1',
                box=dict(x=0, y=0, width=1280, height=800))
    g.container('card', 'Card', ['eyebrow', 'heading', 'tag-design', 'tag-research', 'tag-remote', 'chip', 'old-price', 'sale-price',
                                 'caption', 'approve', 'ribbon'], 'US4',
                evidence=['1 px #dee2e6 border, radius 8 px', 'a footer rule above the button'])
    g.container('orders', 'Table', ['status-1042', 'status-1043', 'status-1044'], 'US4',
                evidence=['a header row and three rows in three columns; the status column holds pills'])
    g.layouts += [dict(container='card', kind='AbsoluteOverlayLayout', children=['ribbon'], overlayOnly=True, assertFrom='US15',
                       evidence=['only the ribbon is an overlay; the card\'s other children keep their flow layout'])]
    g.comment = '''    Synthetic golden "styled-text-gallery" (tasks.md T181; spec US15 Preserve Styled Non-Interactive Text Semantics,
    independent test; quickstart Scenario H). Styled non-interactive text beside look-alike controls: tag chips and a
    dismissible chip (its × glyph a real button), an uppercase eyebrow over the card heading, a struck-through price beside a
    sale price, an underlined link-coloured caption that is not a link, a red ribbon rotated 45° across the card corner, and
    a real "Approve" button styled exactly like the table's "Approved" status pill; a table whose status column holds pills;
    a text-shadowed hero title, a low-contrast DRAFT watermark, a gradient-filled heading, outlined text and vertical
    sidebar text. Plain styled blocks on whole CSS px. Rendered once with `uxc golden render` and committed; expected.json
    text boxes are measured from that render.'''
    return g


GOLDENS = [styled_text_gallery]

REVIEW = {
    'styled-text-gallery': 'To confirm: the tags, chip and status pills as Tag/StatusLabel (never buttons), the × glyph as the chip\'s only '
                           'button named "Remove Berlin", "Approve" as the only other button, the eyebrow as EyebrowText (FEATURED), the '
                           'ribbon as a rotated overlay Ribbon, DRAFT as decorative text hidden from assistive technology, the caption as '
                           'text (not a link), and each recorded text effect reproduced in CSS or raster-preserved with a reported reason.',
}


if __name__ == '__main__':
    run(sys.argv[1], GOLDENS, REVIEW, 'T181', 'US15 Preserve Styled Non-Interactive Text Semantics')
