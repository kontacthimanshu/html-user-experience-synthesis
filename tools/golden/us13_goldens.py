"""The US13 synthetic golden (tasks.md T175): star-rating.

Same three steps and the same layout model as the US4–US10 goldens (us4_goldens.py):

  python tools/golden/us13_goldens.py html     # writes tests/golden/synthetic/star-rating/fixture.html
  uxc golden render tests/golden/synthetic/star-rating/fixture.html --out tests/golden/synthetic/star-rating/mockup.png
  python tools/golden/us13_goldens.py expect   # measures mockup.png, writes expected.json

The star-rating widget of unknown-widget (T139) — the same rounded amber panel holding five drawn stars, three filled —
now in a form context: labelled "Your rating" between a name field and a comments field, above a Submit button. With the
built-in rules it stays Unknown (US8); with the extension rule tests/golden/rules/star-rating.rule.json added through
--rules it is a StarRating, with no code change (spec US13 independent test; quickstart Scenario E). The other controls
must classify the same either way.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import BLUE, FONT, MUTED, TEXT, Golden, run, text_div  # noqa: E402
from us8_goldens import STAR, inner  # noqa: E402

FIELD = 'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/36px ' + FONT + ';'


def star_rating():
    g = Golden('star-rating', 'T175', '#ffffff')
    g.css += ['button { padding: 0; }']
    text_div(g, 'title', None, 80, 56, 600, 24, 28, 'Rate your stay', 700)
    g.el('form', None, 80, 112, 420, 310, tag='form')

    # A name field, the rating, a comments field (placeholder) and Submit, in one column 24 px apart.
    g.el('group-name', 'form', 80, 112, 420, 62)
    text_div(g, 'label-name', 'group-name', 80, 112, 240, 14, 18, 'Your name', 600)
    g.el('name', 'group-name', 80, 136, 420, 38, FIELD + f' color: {TEXT};', 'Ada Lovelace')
    inner(g, 'name', 8, 4)

    # The rating: exactly unknown-widget's panel and stars, 86 px lower (a 220x52 amber panel, 1 px border, radius 10).
    rating = {'fill': '#fff8e1', 'border': '#f0c36d', 'borderWidth': 1, 'radius': 10}
    g.el('group-rating', 'form', 80, 198, 420, 76)
    text_div(g, 'label-rating', 'group-rating', 80, 198, 240, 14, 18, 'Your rating', 600)
    g.el('rating', 'group-rating', 80, 222, 220, 52,
         f"background: {rating['fill']}; border: 1px solid {rating['border']}; border-radius: {rating['radius']}px;", border=1)
    for i in range(5):
        colour = '#f5a623' if i < 3 else '#d0d4d9'
        g.el(f'star-{i + 1}', 'rating', 92 + i * 40, 234, 28, 28, f'background: {colour}; ' + STAR)

    g.el('group-comments', 'form', 80, 298, 420, 62)
    text_div(g, 'label-comments', 'group-comments', 80, 298, 240, 14, 18, 'Comments', 600)
    g.el('comments', 'group-comments', 80, 322, 420, 38, FIELD + f' color: {MUTED};', 'Tell us about your stay')
    inner(g, 'comments', 8, 4)

    btn = 'border-radius: 6px; text-align: center; font: 600 15px/36px ' + FONT + ';'
    g.el('submit', 'form', 80, 384, 120, 38, f'background: {BLUE}; border: 1px solid {BLUE}; color: #ffffff; ' + btn, 'Submit', tag='button')
    inner(g, 'submit', 8, 4)

    g.text_item('title', 'Heading', 'Rate your stay', 'US1')
    g.text_item('label-name', 'Label', 'Your name', 'US1', labelFor='name')
    g.control('name', 'TextInput', 'US1', 'Ada Lovelace', ink='name-inner', ink_field='valueBox')
    g.text_item('label-rating', 'Label', 'Your rating', 'US13', labelFor='rating')
    g.control('rating', 'StarRating', 'US13', rule='star-rating', withoutRule='Unknown', stars=5, filled=3, style=rating,
              evidence=['five drawn stars, three filled, centred in a bordered amber panel', 'labelled above in a form',
                        'recognised only with --rules tests/golden/rules (an extension rule, no code change)'])
    g.text_item('label-comments', 'Label', 'Comments', 'US1', labelFor='comments')
    g.control('comments', 'TextInput', 'US1', None, ink='comments-inner', ink_field='valueBox', placeholder='Tell us about your stay')
    g.control('submit', 'Button', 'US1', 'Submit', ink='submit-inner', ink_field='textBox', variant='primary')

    g.container('page', 'Page', ['title', 'form'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('form', 'Form', ['group-name', 'group-rating', 'group-comments', 'submit'], 'US4', box=False,
                evidence=['three labelled groups and a button in one 420 px column'])
    for key in ('name', 'rating', 'comments'):
        g.container(f'group-{key}', 'FormGroup', [f'label-{key}', key], 'US4', box=False, evidence=['label 6 px above its control, left-aligned'])
    g.layouts += [dict(container='form', kind='VerticalLayout', evidence=['groups and the button 24 px apart in one column'], assertFrom='US5')]
    g.comment = '''    Synthetic golden "star-rating" (tasks.md T175; spec US13 Configure and Extend the Visual Grammar, independent test;
    quickstart Scenario E). The star-rating widget of unknown-widget (a 220x52 amber panel, 1 px #f0c36d border, 10 px
    radius, five 28 px clip-path stars, three gold #f5a623 and two grey) in a form: labelled "Your rating" between a
    "Your name" field and a "Comments" field (placeholder), above a primary Submit button. Classified StarRating only with
    the extension rule tests/golden/rules/star-rating.rule.json (--rules); Unknown with the built-in rules. Plain styled
    blocks on whole CSS px. Rendered once with `uxc golden render` and committed; expected.json text boxes are measured
    from that render.'''
    return g


GOLDENS = [star_rating]

REVIEW = {
    'star-rating': 'To confirm: the rating panel as a StarRating with --rules tests/golden/rules (Unknown without it), labelled by '
                   '"Your rating"; the two fields as TextInputs (the second with a placeholder), Submit as a primary Button, and the '
                   'form as three FormGroups and a button in a VerticalLayout — the same with or without the extension rule.',
}


if __name__ == '__main__':
    run(sys.argv[1], GOLDENS, REVIEW, 'T175', 'US13 Configure and Extend the Visual Grammar')
