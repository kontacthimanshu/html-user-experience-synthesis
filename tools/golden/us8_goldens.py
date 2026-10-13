"""The US8 synthetic golden (tasks.md T139): unknown-widget.

Same three steps and the same layout model as the US4–US7 goldens (us4_goldens.py):

  python tools/golden/us8_goldens.py html     # writes tests/golden/synthetic/unknown-widget/fixture.html
  uxc golden render tests/golden/synthetic/unknown-widget/fixture.html --out tests/golden/synthetic/unknown-widget/mockup.png
  python tools/golden/us8_goldens.py expect   # measures mockup.png, writes expected.json

Three things no rule understands, each of which must survive conversion (spec US8): a custom star-rating-like widget (a
rounded amber panel holding five drawn stars, three filled), a decorative gradient blob, and an unknown container (a
dashed, notched panel no container rule describes) whose children — a label-like line and a primary button — are
recognisable and must stay semantic. Each unknown item records its kind (UnknownControl or UnknownVisualRegion), the
ledger disposition it must end with (GenericPreserved) and the PXR style the render must keep (US8 scenario 2).
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import BLUE, FONT, Golden, run, text_div  # noqa: E402

# A five-pointed star as a clip-path polygon (points on the unit square, top point first).
STAR = 'clip-path: polygon(50% 0%, 61% 35%, 98% 35%, 68% 57%, 79% 91%, 50% 70%, 21% 91%, 32% 57%, 2% 35%, 39% 35%);'


def inner(g, id_, dx, dy):
    """A scan-only region inside a control (dropped from the fixture): inset by dx, dy on every side."""
    n = g.nodes[id_]
    g.el(f'{id_}-inner', id_, n['x'] + dx, n['y'] + dy, n['w'] - 2 * dx, n['h'] - 2 * dy)


def unknown_widget():
    g = Golden('unknown-widget', 'T139', '#ffffff')
    g.css += ['button { padding: 0; }']
    text_div(g, 'title', None, 80, 56, 600, 24, 28, 'Rate your stay', 700)

    # The star rating: a rounded amber panel (1 px border) with five 28 px stars 12 px apart, three gold and two grey.
    rating = {'fill': '#fff8e1', 'border': '#f0c36d', 'borderWidth': 1, 'radius': 10}
    g.el('rating', None, 80, 112, 220, 52,
         f"background: {rating['fill']}; border: 1px solid {rating['border']}; border-radius: {rating['radius']}px;", border=1)
    for i in range(5):
        colour = '#f5a623' if i < 3 else '#d0d4d9'
        g.el(f'star-{i + 1}', 'rating', 92 + i * 40, 124, 28, 28, f'background: {colour}; ' + STAR)

    # The decorative blob: an organic gradient shape with no text, border or context.
    g.el('blob', None, 880, 96, 260, 200,
         'background: radial-gradient(ellipse at 35% 35%, #c3b5f5 0%, #8f7ae5 60%, #6a55c9 100%); '
         'border-radius: 42% 58% 63% 37% / 45% 38% 62% 55%;')

    # The unknown container: a dashed, notched panel (one corner cut) holding a label-like line and a primary button.
    panel = {'fill': '#f1fbf6', 'border': '#3a9b6f', 'borderWidth': 3}
    g.el('lucky', None, 80, 224, 420, 150,
         f"background: {panel['fill']}; border: 3px dashed {panel['border']}; "
         'clip-path: polygon(0 0, calc(100% - 36px) 0, 100% 36px, 100% 100%, 0 100%);', border=3)
    text_div(g, 'lucky-label', 'lucky', 108, 252, 320, 16, 22, 'Feeling lucky today?', 600)
    btn = 'border-radius: 6px; text-align: center; font: 600 15px/36px ' + FONT + ';'
    g.el('spin', 'lucky', 108, 302, 140, 38, f'background: {BLUE}; border: 1px solid {BLUE}; color: #ffffff; ' + btn, 'Spin the wheel', tag='button')
    inner(g, 'spin', 8, 4)

    g.text_item('title', 'Heading', 'Rate your stay', 'US1')
    g.control('rating', 'Unknown', 'US8', unknownKind=['UnknownControl', 'UnknownVisualRegion'], disposition='GenericPreserved', style=rating,
              evidence=['a row of five drawn stars, three filled: no rule describes a rating', 'control-like (a bordered panel of repeated marks)'])
    g.control('blob', 'Unknown', 'US8', role='decorative', unknownKind=['UnknownVisualRegion'], disposition='GenericPreserved',
              style={'fill': '#8f7ae5', 'gradient': 'radial', 'radius': 'organic'},
              evidence=['organic gradient shape: no text, no border, no context'])
    g.text_item('lucky-label', 'Label', 'Feeling lucky today?', 'US8', role='label-like', evidence=['bold line above the button, inside the unknown panel'])
    g.control('spin', 'Button', 'US8', 'Spin the wheel', ink='spin-inner', ink_field='textBox', variant='primary',
              evidence=['a recognisable button inside an unknown container: it stays semantic'])

    g.container('page', 'Page', ['title', 'rating', 'blob', 'lucky'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('lucky', 'Unknown', ['lucky-label', 'spin'], 'US8', unknownKind=['UnknownVisualRegion'], disposition='GenericPreserved', style=panel,
                evidence=['dashed 3 px border and a cut corner: no container rule describes it', 'its children are recognisable'])
    g.comment = '''    Synthetic golden "unknown-widget" (tasks.md T139; spec US8 Preserve Unknown Visual Regions, independent test). Three
    things no rule understands: a star-rating-like widget (a 220x52 amber panel, 1 px #f0c36d border, 10 px radius, holding
    five 28 px clip-path stars, three gold #f5a623 and two grey), a decorative radial-gradient blob with organic radii, and
    an unknown container (a 3 px dashed green panel with its top-right corner cut) whose children are a bold label-like line
    and a primary "Spin the wheel" button — recognisable, so they must stay semantic. Plain styled blocks on whole CSS px.
    Rendered once with `uxc golden render` and committed; expected.json text boxes are measured from that render.'''
    return g


GOLDENS = [unknown_widget]

REVIEW = {
    'unknown-widget': 'To confirm: the star rating as an Unknown region (UnknownControl or UnknownVisualRegion), the blob as a decorative '
                      'UnknownVisualRegion, the dashed panel as an Unknown container whose label-like line and button stay semantic, '
                      'each unknown item ending GenericPreserved in the ledger with its recorded style kept in the render.',
}


if __name__ == '__main__':
    run(sys.argv[1], GOLDENS, REVIEW, 'T139', 'US8 Preserve Unknown Visual Regions')
