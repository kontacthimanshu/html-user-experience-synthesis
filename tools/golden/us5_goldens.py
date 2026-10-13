"""The US5 synthetic goldens (tasks.md T117): layout-mix and overlay-heavy.

Same three steps and the same layout model as the US4 goldens (us4_goldens.py), so fixture and expectations share one source:

  python tools/golden/us5_goldens.py html     # writes tests/golden/synthetic/<name>/fixture.html
  uxc golden render tests/golden/synthetic/<name>/fixture.html --out tests/golden/synthetic/<name>/mockup.png
  python tools/golden/us5_goldens.py expect   # measures mockup.png, writes expected.json

Layout kinds are named as the harness names actual layouts (`<LayoutKind>Layout`: HorizontalLayout, VerticalLayout,
GridLayout, FlowLayout, AbsoluteOverlayLayout). An overlay is a named layout over the overlaying children, with the
element it is anchored to; the page around it keeps a flow layout (US5 scenario 5: no whole-page absolute positioning).
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import BLUE, FONT, MUTED, TEXT, Golden, run, text_div  # noqa: E402

WHITE = '#ffffff'
FIELD = 'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/36px ' + FONT + '; color: ' + TEXT + ';'
CARD = 'background: #ffffff; border: 1px solid #dee2e6; border-radius: 8px;'


def inner(g, id_, dx, dy):
    """A scan-only region inside a control (dropped from the fixture): the control inset by dx, dy."""
    n = g.nodes[id_]
    g.el(f'{id_}-inner', id_, n['x'] + dx, n['y'] + dy, n['w'] - 2 * dx, n['h'] - 2 * dy)


# ======================================================================================================================
def layout_mix():
    g = Golden('layout-mix', 'T117', '#f3f4f6')
    text_div(g, 'title', None, 40, 32, 500, 24, 28, 'Workspace overview', 700)

    # A horizontal two-column section: two equal cards 24 px apart, each a heading over a vertical form of two groups.
    g.el('columns', None, 40, 88, 1200, 252, tag='section')
    sections = [('profile', 'Profile', 40, [('name', 'Display name', 'Ada Lovelace'), ('email', 'Email', 'ada@example.com')]),
                ('billing', 'Billing', 652, [('plan', 'Plan', 'Team, monthly'), ('card', 'Card number', '4242 4242 4242 4242')])]
    for key, heading, x, groups in sections:
        g.el(key, 'columns', x, 88, 588, 252, CARD, border=1)
        text_div(g, f'{key}-title', key, x + 24, 112, 300, 18, 22, heading, 700)
        g.el(f'{key}-form', key, x + 24, 150, 540, 142, tag='form')
        for i, (field, label, value) in enumerate(groups):
            top = 150 + 80 * i
            g.el(f'group-{field}', f'{key}-form', x + 24, top, 540, 62)
            text_div(g, f'label-{field}', f'group-{field}', x + 24, top, 240, 14, 18, label, 600)
            g.el(field, f'group-{field}', x + 24, top + 24, 540, 38, FIELD, value)
            inner(g, field, 8, 4)

    # A repeated card grid: two rows of three 384 x 172 cards, 24 px gutters both ways.
    g.el('card-grid', None, 40, 372, 1200, 368, tag='section')
    cards = [('Analytics', 'Traffic and conversion trends'), ('Reports', 'Scheduled exports and summaries'), ('Deployments', 'Releases across environments'),
             ('Members', 'People and their roles'), ('Integrations', 'Connected apps and webhooks'), ('Audit log', 'Every change, who and when')]
    for i, (heading, body) in enumerate(cards):
        x, y = 40 + 408 * (i % 3), 372 + 196 * (i // 3)
        g.el(f'card-{i + 1}', 'card-grid', x, y, 384, 172, CARD, border=1)
        text_div(g, f'card-{i + 1}-title', f'card-{i + 1}', x + 24, y + 24, 300, 16, 20, heading, 700)
        text_div(g, f'card-{i + 1}-body', f'card-{i + 1}', x + 24, y + 56, 336, 14, 20, body, 400, MUTED)

    # A floating badge straddling the first card's top-right corner (over the card's border and the page).
    g.el('badge-new', None, 388, 361, 48, 22, f'background: #dc3545; color: {WHITE}; border-radius: 11px; text-align: center; font: 700 12px/22px {FONT};', 'New', tag='span')
    inner(g, 'badge-new', 6, 3)

    g.text_item('title', 'Heading', 'Workspace overview', 'US1')
    for key, heading, _, groups in sections:
        g.text_item(f'{key}-title', 'Heading', heading, 'US1')
        for field, label, value in groups:
            g.text_item(f'label-{field}', 'Label', label, 'US1', labelFor=field)
            g.control(field, 'TextInput', 'US1', value, ink=f'{field}-inner', ink_field='valueBox')
    for i, (heading, body) in enumerate(cards, 1):
        g.text_item(f'card-{i}-title', 'Heading', heading, 'US1')
        g.text_item(f'card-{i}-body', 'Paragraph', body, 'US1')
    g.control('badge-new', 'Badge', 'US2', 'New', ink='badge-new-inner', ink_field='textBox', zOrder=1,
              evidence=['a small red pill with short white text', 'overlaps the corner of the first card and the page beside it'])

    g.container('page', 'Page', ['title', 'columns', 'card-grid', 'badge-new'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('columns', 'Row', ['profile', 'billing'], 'US5', evidence=['two equal 588 px cards on one row, 24 px apart'])
    for key, _, _, groups in sections:
        g.container(key, 'Card', [f'{key}-title', f'{key}-form'], 'US4')
        g.container(f'{key}-form', 'Form', [f'group-{f}' for f, _, _ in groups], 'US4', box=False)
        for field, _, _ in groups:
            g.container(f'group-{field}', 'FormGroup', [f'label-{field}', field], 'US4', box=False)
    g.container('card-grid', 'Grid', [f'card-{i}' for i in range(1, 7)], 'US5', evidence=['six equal cards in two rows of three, 24 px gutters'])
    for i in range(1, 7):
        g.container(f'card-{i}', 'Card', [f'card-{i}-title', f'card-{i}-body'], 'US4')

    g.layouts += [
        dict(container='page', kind='VerticalLayout', children=['title', 'columns', 'card-grid'], evidence=['title, columns and grid stacked, left edges at 40'], assertFrom='US5'),
        dict(container='columns', kind='HorizontalLayout', equalColumns=True, gap=24, responsive='col-12 col-md-6',
             evidence=['two children of equal width and height on one row'], assertFrom='US5'),
        dict(container='profile-form', kind='VerticalLayout', gap=18, assertFrom='US5'),
        dict(container='billing-form', kind='VerticalLayout', gap=18, assertFrom='US5'),
        dict(container='card-grid', kind='GridLayout', columns=3, rows=2, tracks=dict(columns=[384, 384, 384], rows=[172, 172], columnGap=24, rowGap=24),
             evidence=['repeated widths, heights and gutters on shared row and column edges'], assertFrom='US5'),
        dict(id='badge-overlay', kind='AbsoluteOverlayLayout', children=['badge-new'], anchor='card-1',
             evidence=['overlaps its anchor and the page; removing it leaves the grid a valid flow layout'], assertFrom='US5'),
    ]
    g.comment = '''    Synthetic golden "layout-mix" (tasks.md T117; spec US5 Infer Layout Independently from Control Type, independent
    test: vertical form groups, a horizontal two-column section, a repeated card grid). A heading; a two-column section of
    two equal cards (Profile, Billing), each a heading over a vertical form of two label-input groups; a grid of six equal
    cards in two rows of three with 24 px gutters; and a floating "New" badge straddling the first card's top-right corner
    (US5 scenario 5: an overlay, the rest in flow). Plain styled blocks on whole CSS px. Rendered once with
    `uxc golden render` and committed; expected.json text boxes are measured from that render.'''
    return g


def overlay_heavy():
    g = Golden('overlay-heavy', 'T117', WHITE)
    g.css += ['ul, li { list-style: none; padding: 0; }', 'button { padding: 0; }']   # no user-agent bullets or button padding
    g.el('header', None, 0, 0, 1280, 64, 'background: #ffffff; border-bottom: 1px solid #dee2e6;', tag='header')
    text_div(g, 'dashboard-title', 'header', 24, 20, 240, 20, 24, 'Dashboard', 700)
    g.el('bell', 'header', 1144, 12, 40, 40, 'background: #ffffff; border: 1px solid #ced4da; border-radius: 8px;', tag='button')
    g.el('bell-icon', 'bell', 1152, 24, 16, 16, 'background: #6c757d; border-radius: 3px;')
    g.el('avatar', 'header', 1200, 10, 44, 44, f'background: #6c757d; border-radius: 50%; color: {WHITE}; text-align: center; font: 600 14px/44px {FONT};', 'AL')
    inner(g, 'avatar', 10, 12)
    # Layered on the header: a count badge over the bell's top-right corner, a status dot over the avatar's bottom-right.
    g.el('bell-count', None, 1170, 6, 20, 20, f'background: #dc3545; border-radius: 50%; color: {WHITE}; text-align: center; font: 700 11px/20px {FONT};', '3', tag='span')
    inner(g, 'bell-count', 4, 4)
    g.el('avatar-status', None, 1232, 42, 14, 14, 'background: #198754; border: 2px solid #ffffff; border-radius: 50%;', tag='span')

    g.el('hero', None, 40, 96, 1200, 220, 'background: #343a40; border-radius: 8px;', tag='section')
    text_div(g, 'hero-title', 'hero', 72, 176, 600, 28, 32, 'Quarterly review', 700, WHITE)
    text_div(g, 'hero-body', 'hero', 72, 220, 700, 16, 20, 'Revenue, retention and the roadmap for next quarter', 400, '#ced4da')
    # A ribbon straddling the hero's left edge.
    g.el('ribbon', None, 24, 112, 96, 24, f'background: #ffc107; color: {TEXT}; border-radius: 4px; text-align: center; font: 700 12px/24px {FONT};', 'Featured', tag='span')
    inner(g, 'ribbon', 6, 3)

    g.el('activity', None, 40, 348, 1200, 288, tag='ul')
    items = [('Ada Lovelace', 'Commented on the roadmap'), ('Charles Babbage', 'Uploaded the revised drawings'),
             ('Grace Hopper', 'Moved the compiler review to Friday'), ('Alan Turing', 'Closed three issues')]
    for i, (who, what) in enumerate(items, 1):
        top = 348 + 72 * (i - 1)
        g.el(f'item-{i}', 'activity', 40, top, 1200, 72, 'border-bottom: 1px solid #dee2e6;', tag='li')
        text_div(g, f'who-{i}', f'item-{i}', 64, top + 14, 300, 15, 20, who, 600)
        text_div(g, f'what-{i}', f'item-{i}', 64, top + 38, 400, 14, 18, what, 400, MUTED)
    # A tooltip over the first two rows' boundary, and a floating action button over the last row's right end.
    g.el('tooltip', None, 560, 404, 132, 32, f'background: #212529; color: {WHITE}; border-radius: 6px; text-align: center; font: 13px/32px {FONT};', 'Copy link', tag='div')
    inner(g, 'tooltip', 8, 4)
    g.el('fab', None, 1176, 600, 56, 56, f'background: {BLUE}; border: 0; color: {WHITE}; border-radius: 50%; text-align: center; font: 400 28px/56px {FONT};', '+', tag='button')
    inner(g, 'fab', 14, 14)

    g.text_item('dashboard-title', 'Heading', 'Dashboard', 'US1')
    g.control('bell', 'Button', 'US2', variant='icon-only', evidence=['a 40 px outlined square holding only an icon'])
    g.control('avatar', 'Avatar', 'US9', 'AL', ink='avatar-inner', ink_field='textBox')
    g.control('bell-count', 'Badge', 'US2', '3', ink='bell-count-inner', ink_field='textBox', zOrder=1, overlays='bell')
    g.control('avatar-status', 'Unknown', 'US8', role='status-dot', zOrder=1, overlays='avatar', evidence=['a 14 px green dot with a white ring over the avatar'])
    g.text_item('hero-title', 'Heading', 'Quarterly review', 'US1')
    g.text_item('hero-body', 'Paragraph', 'Revenue, retention and the roadmap for next quarter', 'US1')
    g.control('ribbon', 'Ribbon', 'US15', 'Featured', ink='ribbon-inner', ink_field='textBox', zOrder=1, overlays='hero')
    for i, (who, what) in enumerate(items, 1):
        g.text_item(f'who-{i}', 'Paragraph', who, 'US1')
        g.text_item(f'what-{i}', 'Paragraph', what, 'US1')
    g.control('tooltip', 'TooltipLike', 'US4', 'Copy link', ink='tooltip-inner', ink_field='textBox', zOrder=1, overlays='activity')
    g.control('fab', 'Button', 'US2', '+', ink='fab-inner', ink_field='textBox', variant='primary', zOrder=1, overlays='item-4')

    g.container('page', 'Page', ['header', 'hero', 'activity', 'bell-count', 'avatar-status', 'ribbon', 'tooltip', 'fab'], 'US1',
                box=dict(x=0, y=0, width=1280, height=800), zOrder=0)
    g.container('header', 'Toolbar', ['dashboard-title', 'bell', 'avatar'], 'US4')
    g.container('hero', 'Section', ['hero-title', 'hero-body'], 'US4')
    g.container('activity', 'List', [f'item-{i}' for i in range(1, 5)], 'US4')
    for i in range(1, 5):
        g.container(f'item-{i}', 'Row', [f'who-{i}', f'what-{i}'], 'US4')

    overlays = [('bell-count', 'bell'), ('avatar-status', 'avatar'), ('ribbon', 'hero'), ('tooltip', 'activity'), ('fab', 'item-4')]
    g.layouts += [
        dict(container='page', kind='VerticalLayout', children=['header', 'hero', 'activity'], absolute=False,
             evidence=['header, hero and list stacked in flow; only the five layered elements are overlays'], assertFrom='US5'),
        dict(container='header', kind='HorizontalLayout', assertFrom='US5'),
        dict(container='activity', kind='VerticalLayout', gap=0, assertFrom='US5'),
    ] + [dict(id=f'{child}-overlay', kind='AbsoluteOverlayLayout', children=[child], anchor=anchor, assertFrom='US5') for child, anchor in overlays]
    g.comment = '''    Synthetic golden "overlay-heavy" (tasks.md T117; spec US5 scenario 5: overlays, badges, floating icons and other
    layered structure without converting the whole page to absolute positioning). A header (title, an outlined icon button,
    an avatar), a dark hero banner and a four-row activity list, all in flow; over them five layered elements: a count badge
    on the bell's corner, a status dot on the avatar, a "Featured" ribbon across the hero's left edge, a tooltip across the
    first two rows and a floating action button over the last row. Plain styled blocks on whole CSS px. Rendered once with
    `uxc golden render` and committed; expected.json text boxes are measured from that render.'''
    return g


GOLDENS = [layout_mix, overlay_heavy]

REVIEW = {
    'layout-mix': 'To confirm: the two-column section as a Row with a HorizontalLayout of equal columns (col-12 col-md-6), the six cards as a Grid container with a 3 x 2 GridLayout, each form a VerticalLayout, and the New badge as an AbsoluteOverlayLayout anchored to the first card.',
    'overlay-heavy': 'To confirm: the five layered elements (count badge, status dot, ribbon, tooltip, floating button) as AbsoluteOverlayLayouts with their anchors, the page as a VerticalLayout in flow, the status dot as Unknown (there is no StatusIndicator type), and the bell as an icon-only Button.',
}


if __name__ == '__main__':
    run(sys.argv[1], GOLDENS, REVIEW, 'T117', 'US5 Infer Layout Independently from Control Type')
