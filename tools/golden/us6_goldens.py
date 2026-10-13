"""The US6 synthetic golden (tasks.md T124): two-aligned-inputs.

Same three steps and the same layout model as the US4/US5 goldens (us4_goldens.py):

  python tools/golden/us6_goldens.py html     # writes tests/golden/synthetic/two-aligned-inputs/fixture.html
  uxc golden render tests/golden/synthetic/two-aligned-inputs/fixture.html --out tests/golden/synthetic/two-aligned-inputs/mockup.png
  python tools/golden/us6_goldens.py expect   # measures mockup.png, writes expected.json

Besides controls, containers and layouts, expected.json lists the spatial relations the spatial graph must record between
named items (`relations`: from, kind, to; kinds as in Uxc.Spatial.RelationKind). The boxes are the absolute geometry the
VOM must keep exactly (X, Y, W, H) and that semantic-model.json and layout.json carry as sourceGeometry.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import FONT, TEXT, Golden, run, text_div  # noqa: E402

FIELD = 'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/36px ' + FONT + '; color: ' + TEXT + ';'


def two_aligned_inputs():
    g = Golden('two-aligned-inputs', 'T124', '#ffffff')
    text_div(g, 'title', None, 80, 64, 400, 24, 28, 'Create your account', 700)
    fields = [('email', 'Email address', 'ada@example.com', 'TextInput', 128), ('password', 'Password', '•' * 10, 'PasswordInput', 208)]
    for key, label, value, _, top in fields:
        text_div(g, f'label-{key}', None, 80, top, 240, 14, 18, label, 600)
        g.el(key, None, 80, top + 24, 360, 38, FIELD, value)
        n = g.nodes[key]
        g.el(f'{key}-inner', key, n['x'] + 8, n['y'] + 4, n['w'] - 16, n['h'] - 8)   # scan region only

    g.text_item('title', 'Heading', 'Create your account', 'US1')
    for key, label, value, type_, _ in fields:
        g.text_item(f'label-{key}', 'Label', label, 'US1', labelFor=key)
        g.control(key, type_, 'US1', value if type_ == 'TextInput' else None, ink=f'{key}-inner', ink_field='valueBox')

    g.container('page', 'Page', ['title', 'label-email', 'email', 'label-password', 'password'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.layouts += [dict(container='page', kind='VerticalLayout', children=['title', 'label-email', 'email', 'label-password', 'password'],
                       evidence=['one column at x = 80: a heading, then two label-input pairs 80 px apart'], assertFrom='US5')]
    g.relations = [
        dict(**{'from': 'email', 'kind': 'AlignedLeftWith', 'to': 'password'}, assertFrom='US6'),
        dict(**{'from': 'email', 'kind': 'SameWidthAs', 'to': 'password'}, assertFrom='US6'),
        dict(**{'from': 'email', 'kind': 'SameHeightAs', 'to': 'password'}, assertFrom='US6'),
        dict(**{'from': 'email', 'kind': 'Above', 'to': 'password'}, assertFrom='US6'),
        dict(**{'from': 'password', 'kind': 'Below', 'to': 'email'}, assertFrom='US6'),
        dict(**{'from': 'label-email', 'kind': 'Above', 'to': 'email'}, assertFrom='US6'),
    ]
    g.comment = '''    Synthetic golden "two-aligned-inputs" (tasks.md T124; spec US6 Preserve Absolute and Relational Geometry, independent
    test: two aligned textboxes). A heading and two label-input pairs in one column at x = 80: an email field holding a
    value and a password field holding masked dots, both 360 x 38 px, 80 px apart, left edges and widths equal. Plain
    styled blocks on whole CSS px. Rendered once with `uxc golden render` and committed; expected.json text boxes are
    measured from that render, and its relations name what the spatial graph must record.'''
    return g


GOLDENS = [two_aligned_inputs]

REVIEW = {
    'two-aligned-inputs': 'To confirm: the two fields as TextInput and PasswordInput with their labels linked, and the relations AlignedLeftWith, SameWidthAs, SameHeightAs, Above/Below between them (the boxes are exact by construction).',
}


if __name__ == '__main__':
    run(sys.argv[1], GOLDENS, REVIEW, 'T124', 'US6 Preserve Absolute and Relational Geometry')
