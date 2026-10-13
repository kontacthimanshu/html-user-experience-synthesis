"""The US10 synthetic goldens (tasks.md T162): dashboard and inconsistent-design.

Same three steps and the same layout model as the US4–US9 goldens (us4_goldens.py), so fixture and expectations share one source:

  python tools/golden/us10_goldens.py html     # writes each golden's fixture.html
  uxc golden render tests/golden/synthetic/<name>/fixture.html --out tests/golden/synthetic/<name>/mockup.png
  python tools/golden/us10_goldens.py expect   # measures mockup.png, writes expected.json

dashboard repeats structure on purpose: a grid of six stat cards (five identical in structure and style, one outlier that
differs materially), and a filter bar of three identical labelled fields. Its expected.json adds `patterns` (the repeated
groups, their members and outliers) and `tokens` (the values used often enough, and identically, to become design tokens).

inconsistent-design varies on purpose: cards whose corner radii and gaps all differ by a few px, and fields of slightly
different heights. Its expected.json adds `inconsistent`: the values the generated CSS must keep as they are (US10 scenario 5:
no normalising for artificial consistency).
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import FONT, MUTED, TEXT, Golden, run, text_div  # noqa: E402

WHITE = '#ffffff'
BORDER = '#dee2e6'
CARD = f'background: {WHITE}; border: 1px solid {BORDER}; border-radius: 12px;'
FIELD = f'background: {WHITE}; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/36px {FONT}; color: {TEXT};'


def inner(g, id_, dx, dy):
    """A scan-only region inside a control (dropped from the fixture): the control inset by dx, dy."""
    n = g.nodes[id_]
    g.el(f'{id_}-inner', id_, n['x'] + dx, n['y'] + dy, n['w'] - 2 * dx, n['h'] - 2 * dy)


# ======================================================================================================================
def dashboard():
    g = Golden('dashboard', 'T162', '#f4f6f8')
    text_div(g, 'title', None, 40, 32, 500, 24, 28, 'Sales dashboard', 700)

    # A filter bar: three identical labelled fields, 24 px apart.
    g.el('filters', None, 40, 84, 768, 62, tag='form')
    filters = [('region', 'Region', 'Europe'), ('channel', 'Channel', 'Online'), ('period', 'Period', 'Last 30 days')]
    for i, (key, label, value) in enumerate(filters):
        x = 40 + 264 * i
        g.el(f'group-{key}', 'filters', x, 84, 240, 62)
        text_div(g, f'label-{key}', f'group-{key}', x, 84, 240, 14, 18, label, 600)
        g.el(key, f'group-{key}', x, 108, 240, 38, FIELD, value)
        inner(g, key, 8, 4)

    # A grid of six 384 x 152 stat cards, 24 px gutters. Cards 1–5: a muted label, a large value, a muted trend line.
    # Card 6 is the outlier: a warning-coloured card with a 2 px amber border, square corners, a heading and a progress bar.
    g.el('stats', None, 40, 178, 1200, 328, tag='section')
    stats = [('Revenue', '$48,210', '+12% vs last month'), ('Orders', '1,284', '+4% vs last month'), ('Customers', '892', '+9% vs last month'),
             ('Refunds', '23', '-2% vs last month'), ('Avg. basket', '$37.54', '+1% vs last month')]
    for i in range(6):
        x, y = 40 + 408 * (i % 3), 178 + 176 * (i // 3)
        key = f'card-{i + 1}'
        if i < 5:
            label, value, trend = stats[i]
            g.el(key, 'stats', x, y, 384, 152, CARD, border=1)
            text_div(g, f'{key}-label', key, x + 24, y + 24, 300, 14, 18, label, 600, MUTED)
            text_div(g, f'{key}-value', key, x + 24, y + 52, 300, 32, 40, value, 700)
            text_div(g, f'{key}-trend', key, x + 24, y + 104, 300, 13, 18, trend, 400, MUTED)
        else:
            g.el(key, 'stats', x, y, 384, 152, 'background: #fff3cd; border: 2px solid #ffc107; border-radius: 0;', border=2)
            text_div(g, f'{key}-label', key, x + 24, y + 24, 300, 16, 20, 'Quarterly target', 700, '#664d03')
            g.el(f'{key}-track', key, x + 24, y + 72, 336, 12, 'background: #ffe69c; border-radius: 6px;')
            g.el(f'{key}-bar', f'{key}-track', x + 24, y + 72, 228, 12, 'background: #ffc107; border-radius: 6px;')
            text_div(g, f'{key}-note', key, x + 24, y + 104, 300, 13, 18, '68% of the quarter target', 400, '#664d03')

    g.text_item('title', 'Heading', 'Sales dashboard', 'US1')
    for key, label, value in filters:
        g.text_item(f'label-{key}', 'Label', label, 'US1', labelFor=key)
        g.control(key, 'TextInput', 'US1', value, ink=f'{key}-inner', ink_field='valueBox')
    for i in range(1, 6):
        label, value, trend = stats[i - 1]
        g.text_item(f'card-{i}-label', 'Label', label, 'US1')
        g.text_item(f'card-{i}-value', 'Paragraph', value, 'US1')
        g.text_item(f'card-{i}-trend', 'Paragraph', trend, 'US1')
    g.text_item('card-6-label', 'Heading', 'Quarterly target', 'US1')
    g.control('card-6-track', 'ProgressBar', 'US2', state={'value': 68})
    g.text_item('card-6-note', 'Paragraph', '68% of the quarter target', 'US1')

    g.container('page', 'Page', ['title', 'filters', 'stats'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('filters', 'Form', [f'group-{k}' for k, _, _ in filters], 'US4', box=False)
    for key, _, _ in filters:
        g.container(f'group-{key}', 'FormGroup', [f'label-{key}', key], 'US4', box=False)
    g.container('stats', 'Grid', [f'card-{i}' for i in range(1, 7)], 'US5', evidence=['six equal cards in two rows of three, 24 px gutters'])
    for i in range(1, 6):
        g.container(f'card-{i}', 'Card', [f'card-{i}-label', f'card-{i}-value', f'card-{i}-trend'], 'US4')
    g.container('card-6', 'Card', ['card-6-label', 'card-6-track', 'card-6-note'], 'US4')

    g.layouts += [
        dict(container='page', kind='VerticalLayout', children=['title', 'filters', 'stats'], assertFrom='US5'),
        dict(container='filters', kind='HorizontalLayout', gap=24, assertFrom='US5'),
        dict(container='stats', kind='GridLayout', columns=3, rows=2, tracks=dict(columns=[384, 384, 384], rows=[152, 152], columnGap=24, rowGap=24),
             assertFrom='US5'),
    ]
    g.patterns = [
        dict(id='stat-cards', members=[f'card-{i}' for i in range(1, 6)], outliers=['card-6'],
             commonGeometry=dict(width=384, height=152), commonSpacing=24,
             evidence=['five cards with the same children (label, value, trend), size, fill, border and radius',
                       'card-6 shares the size and the grid but differs materially: fill, border, radius and children'],
             assertFrom='US10'),
        dict(id='filter-fields', members=[k for k, _, _ in filters], outliers=[],
             commonGeometry=dict(width=240, height=38), commonSpacing=24,
             evidence=['three fields of the same size and style on one row, 24 px apart, each with a label above'], assertFrom='US10'),
    ]
    g.tokens = dict(
        colors=[dict(value=BORDER, minUses=5, evidence='the stat cards\' 1 px border'),
                dict(value='#ced4da', minUses=3, evidence='the fields\' 1 px border')],
        radii=[dict(value=12, minUses=5), dict(value=6, minUses=3)],
        controlHeights=[dict(value=38, minUses=3)],
        spacing=[dict(value=24, minUses=3)],
        notTokens=[dict(kind='radii', value=0, reason='used once, by the outlier card'),
                   dict(kind='colors', value='#ffc107', reason='the outlier\'s border and bar: twice, below the three uses a token needs')],
        assertFrom='US10')
    g.comment = '''    Synthetic golden "dashboard" (tasks.md T162; spec US10 Infer Repeated Patterns and Design Tokens, independent test:
    repeated cards and fields). A heading; a filter bar of three identical labelled fields (240 x 38, 24 px apart); and a grid
    of six 384 x 152 stat cards with 24 px gutters: five identical in structure and style (white, 1 px #dee2e6 border, 12 px
    radius; a label, a large value and a trend line), and one outlier (amber fill and 2 px border, square corners, a heading,
    a progress bar and a note). Plain styled blocks on whole CSS px. Rendered once with `uxc golden render` and committed;
    expected.json text boxes are measured from that render, its patterns and tokens follow from the construction.'''
    return g


def inconsistent_design():
    g = Golden('inconsistent-design', 'T162', '#f8f9fa')
    text_div(g, 'title', None, 40, 32, 500, 24, 28, 'Account settings', 700)

    # Four cards in a column whose radii (5, 8, 11, 15 px) and gaps (14, 21, 29 px) all differ: no value repeats.
    radii, gaps = [5, 8, 11, 15], [14, 21, 29]
    heights = [36, 39, 43, 37]   # one field per card, of slightly different heights
    names = [('profile', 'Profile', 'Display name', 'Ada Lovelace'), ('security', 'Security', 'Recovery email', 'ada@example.com'),
             ('billing', 'Billing', 'Company', 'Analytical Engines Ltd'), ('notify', 'Notifications', 'Digest', 'Weekly')]
    y = 88
    for i, (key, heading, label, value) in enumerate(names):
        h = 140
        g.el(key, None, 40, y, 640, h, f'background: {WHITE}; border: 1px solid {BORDER}; border-radius: {radii[i]}px;', border=1)
        text_div(g, f'{key}-title', key, 64, y + 20, 400, 16, 20, heading, 700)
        text_div(g, f'{key}-label', key, 64, y + 52, 400, 14, 18, label, 600)
        field_style = f'background: {WHITE}; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/{heights[i] - 2}px {FONT}; color: {TEXT};'
        g.el(f'{key}-field', key, 64, y + 76, 400, heights[i], field_style, value)
        inner(g, f'{key}-field', 8, 4)
        y += h + (gaps[i] if i < len(gaps) else 0)

    g.text_item('title', 'Heading', 'Account settings', 'US1')
    for key, heading, label, value in names:
        g.text_item(f'{key}-title', 'Heading', heading, 'US1')
        g.text_item(f'{key}-label', 'Label', label, 'US1', labelFor=f'{key}-field')
        g.control(f'{key}-field', 'TextInput', 'US1', value, ink=f'{key}-field-inner', ink_field='valueBox')

    g.container('page', 'Page', ['title'] + [k for k, _, _, _ in names], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    for key, _, _, _ in names:
        g.container(key, 'Card', [f'{key}-title', f'{key}-label', f'{key}-field'], 'US4')
    g.layouts += [dict(container='page', kind='VerticalLayout', children=['title'] + [k for k, _, _, _ in names], assertFrom='US5')]
    g.inconsistent = dict(
        radii=dict(values=radii, of=[k for k, _, _, _ in names], evidence='each card its own corner radius'),
        gaps=dict(values=gaps, between=[[names[i][0], names[i + 1][0]] for i in range(3)], evidence='each gap between cards differs'),
        controlHeights=dict(values=heights, of=[f'{k}-field' for k, _, _, _ in names], evidence='each field its own height'),
        rule='every listed value appears in uxc.css as measured; none is replaced by a token or a neighbouring value (FR-159)',
        assertFrom='US10')
    g.comment = '''    Synthetic golden "inconsistent-design" (tasks.md T162; spec US10 scenario 5: visually inconsistent values are not
    normalised). A heading over four settings cards in a column: corner radii 5, 8, 11 and 15 px, gaps 14, 21 and 29 px, each
    card a heading, a label and a field, the fields 36, 39, 43 and 37 px high. No radius, gap or field height repeats, so none
    may become a token, and the generated CSS must keep every one as measured. Rendered once with `uxc golden render` and
    committed; expected.json text boxes are measured from that render.'''
    return g


GOLDENS = [dashboard, inconsistent_design]

REVIEW = {
    'dashboard': 'To confirm: the title, the three labelled filter fields, the six stat cards in a 3 x 2 grid with their texts and the '
                 'outlier\'s progress bar; the two pattern groups (five stat cards with card-6 the outlier, three fields) and the tokens.',
    'inconsistent-design': 'To confirm: the title and the four cards with their headings, labels and fields; the varied radii, gaps and '
                           'field heights listed under `inconsistent`, which must survive unnormalised.',
}


if __name__ == '__main__':
    run(sys.argv[1], GOLDENS, REVIEW, 'T162', 'US10 Infer Repeated Patterns and Design Tokens')
