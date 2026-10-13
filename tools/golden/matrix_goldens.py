"""The remaining Golden Mock-up Test Matrix goldens (tasks.md T199): registration-form, large-text-form, radio-form,
checkbox-form, settings-panel, search-ui.

Same steps and the same layout model as the US4–US15 goldens (us4_goldens.py), plus a 2x render of each:

  python tools/golden/matrix_goldens.py html     # writes tests/golden/synthetic/<name>/fixture.html
  uxc golden render tests/golden/synthetic/<name>/fixture.html --out tests/golden/synthetic/<name>/mockup.png
  uxc golden render tests/golden/synthetic/<name>/fixture.html --out tests/golden/synthetic/<name>/mockup@2x.png --scale 2
  python tools/golden/matrix_goldens.py expect   # measures mockup.png (1x), writes expected.json

Controls are drawn as in the controls gallery (T080): plain styled blocks on whole CSS px, checkboxes, radios and toggles
built from bordered boxes (no native widget appearance but the text area's own resize grip), so edges are crisp and the
render does not depend on platform widget themes. expected.json boxes are measured from the 1x render.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
from us4_goldens import BLUE, FONT, MUTED, TEXT, Golden, run, text_div  # noqa: E402

BORDER = '#dee2e6'
FIELD = f'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/36px {FONT};'
BTN = f'border-radius: 6px; text-align: center; font: 600 15px/36px {FONT};'
PRIMARY = f'background: {BLUE}; border: 1px solid {BLUE}; color: #ffffff; ' + BTN
SECONDARY = 'background: #ffffff; border: 1px solid #6c757d; color: #6c757d; ' + BTN
CARD = f'background: #ffffff; border: 1px solid {BORDER}; border-radius: 8px;'

# The controls gallery's checkbox, radio and toggle drawings (classes, so the radio dot and the toggle knob can be pseudo-elements).
CHOICE_CSS = [
    '.check { border: 1px solid #adb5bd; border-radius: 4px; background: #ffffff; }',
    f'.check.on {{ background: {BLUE}; border-color: {BLUE}; }}',
    '.radio { border: 1px solid #adb5bd; border-radius: 50%; background: #ffffff; }',
    f'.radio.on {{ background: {BLUE}; border-color: {BLUE}; }}',
    '.radio.on::after { content: ""; position: absolute; left: 4px; top: 4px; width: 6px; height: 6px; border-radius: 50%; background: #ffffff; }',
    '.toggle { border: 1px solid #adb5bd; border-radius: 9px; background: #ffffff; }',
    '.toggle::after { content: ""; position: absolute; left: 2px; top: 2px; width: 12px; height: 12px; border-radius: 50%; background: #adb5bd; }',
    f'.toggle.on {{ background: {BLUE}; border-color: {BLUE}; }}',
    '.toggle.on::after { left: 18px; background: #ffffff; }',
]
TICK = ('<svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true" style="left: -1px; top: -1px;">'
        '<polyline points="4,8.5 7,11.5 12.5,5" fill="none" stroke="#ffffff" stroke-width="2"/></svg>')
DASH = ('<svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true" style="left: -1px; top: -1px;">'
        '<rect x="4" y="7" width="8" height="2" fill="#ffffff"/></svg>')
MAGNIFIER = ('<svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true" style="left: {x}px; top: 10px;">'
             '<circle cx="6.5" cy="6.5" r="4.5" fill="none" stroke="#6c757d" stroke-width="2"/>'
             '<line x1="10" y1="10" x2="14" y2="14" stroke="#6c757d" stroke-width="2" stroke-linecap="round"/></svg>')


def scan(g, id_, parent, x, y, w, h):
    """A scan-only region (`*-inner`, dropped from the fixture): where an expected box's ink is measured."""
    g.el(id_, parent, x, y, w, h)


def label(g, id_, parent, x, y, w, text):
    """A field label: 14 px semibold on an 18 px line."""
    return text_div(g, id_, parent, x, y, w, 14, 18, text, 600)


def field(g, id_, parent, x, y, w, value, placeholder=False, h=38):
    """A bordered single-line field; `<id>-inner` is its inside, clear of the border and the rounded corners."""
    g.el(id_, parent, x, y, w, h, FIELD + f' color: {MUTED if placeholder else TEXT};', value)
    scan(g, f'{id_}-inner', id_, x + 8, y + 4, w - 16, h - 8)


def button(g, id_, parent, x, y, w, text, style=PRIMARY, h=38):
    g.el(id_, parent, x, y, w, h, style, text, tag='button')
    scan(g, f'{id_}-inner', id_, x + 8, y + 4, w - 16, h - 8)


def choice(g, kind, id_, parent, x, y, text, on=False, mixed=False, label_width=None):
    """A checkbox or radio (16 px) or toggle (34x18) with its label 10 px to its right; `<id>-label-inner` scans the label."""
    w, h = (34, 18) if kind == 'toggle' else (16, 16)
    inner = (DASH if mixed else TICK) if kind == 'check' and on else ''
    g.el(id_, parent, x, y, w, h, '', inner, cls=f'{kind} on' if on else kind)
    lx, ly, lw = x + w + 10, y + (h - 18) // 2, label_width or 8 * len(text) + 16
    text_div(g, f'label-{id_}', parent, lx, ly, lw, 14, 18, text)
    scan(g, f'{id_}-label-inner', parent, lx - 3, ly - 3, lw + 6, 24)


def checkbox_item(g, id_, text, state, story='US2', **extra):
    g.control(id_, 'Checkbox', story, text, ink=f'{id_}-label-inner', ink_field='labelBox', state=state, **extra)


def radio_item(g, id_, text, group, selected, story='US2', **extra):
    g.control(id_, 'RadioButton', story, text, ink=f'{id_}-label-inner', ink_field='labelBox', group=group, state={'selected': selected}, **extra)


def page(g, children):
    g.container('page', 'Page', children, 'US1', box=dict(x=0, y=0, width=1280, height=800))


# ======================================================================================================================
def registration_form():
    g = Golden('registration-form', 'T199', '#f3f4f6')
    g.css += CHOICE_CSS
    cx, cy, cw = 390, 100, 500
    g.el('card', None, cx, cy, cw, 598, CARD, tag='main', border=1)
    text_div(g, 'title', 'card', cx + 32, cy + 32, 400, 24, 28, 'Create your account', 700)
    text_div(g, 'subtitle', 'card', cx + 32, cy + 66, 400, 14, 20, 'It takes less than a minute.', 400, MUTED)
    top = cy + 108
    g.el('form', 'card', cx + 32, top, 436, 414, tag='form')
    # The repeated form groups: two half-width ones on one row, then three full-width ones, 80 px apart.
    g.el('names-row', 'form', cx + 32, top, 436, 62)
    halves = [('first', 'First name', 'Ada', cx + 32), ('last', 'Last name', 'Lovelace', cx + 256)]
    for key, text, value, x in halves:
        g.el(f'group-{key}', 'names-row', x, top, 212, 62)
        label(g, f'label-{key}', f'group-{key}', x, top, 180, text)
        field(g, key, f'group-{key}', x, top + 24, 212, value)
    dots = '<span style="position: static; letter-spacing: 2px; font-size: 18px;">&#x2022;&#x2022;&#x2022;&#x2022;&#x2022;&#x2022;&#x2022;&#x2022;</span>'
    fulls = [('email', 'Email', 'you@example.com', True), ('password', 'Password', dots, False), ('confirm', 'Confirm password', dots, False)]
    for i, (key, text, value, placeholder) in enumerate(fulls, 1):
        y = top + 80 * i
        g.el(f'group-{key}', 'form', cx + 32, y, 436, 62)
        label(g, f'label-{key}', f'group-{key}', cx + 32, y, 300, text)
        field(g, key, f'group-{key}', cx + 32, y + 24, 436, value, placeholder)
    choice(g, 'check', 'terms', 'form', cx + 32, top + 330, 'I agree to the terms of service', label_width=260)
    button(g, 'create', 'form', cx + 32, top + 372, 436, 'Create account', h=42)
    g.el('signin', 'card', cx + 32, top + 440, 200, 18, f'font: 14px/18px {FONT}; color: {BLUE}; text-decoration: underline;', 'Sign in instead')

    g.text_item('title', 'Heading', 'Create your account', 'US1', headingLevel=1)
    g.text_item('subtitle', 'Paragraph', 'It takes less than a minute.', 'US1')
    for key, text, value, _ in halves:
        g.text_item(f'label-{key}', 'Label', text, 'US1', labelFor=key)
        g.control(key, 'TextInput', 'US1', value, ink=f'{key}-inner', ink_field='valueBox')
    g.text_item('label-email', 'Label', 'Email', 'US1', labelFor='email')
    g.control('email', 'TextInput', 'US1', None, ink='email-inner', ink_field='valueBox', placeholder='you@example.com')
    for key, text in (('password', 'Password'), ('confirm', 'Confirm password')):
        g.text_item(f'label-{key}', 'Label', text, 'US1', labelFor=key)
        g.control(key, 'PasswordInput', 'US2', ink=f'{key}-inner', ink_field='valueBox', evidence=['eight masking dots'])
    checkbox_item(g, 'terms', 'I agree to the terms of service', {'checked': False})
    g.control('create', 'Button', 'US1', 'Create account', ink='create-inner', ink_field='textBox', variant='primary')
    g.text_item('signin', 'Link', 'Sign in instead', 'US2')

    page(g, ['card'])
    g.container('card', 'Card', ['title', 'subtitle', 'form', 'signin'], 'US4', title='title',
                evidence=['1 px #dee2e6 border, radius 8 px, white on #f3f4f6', 'a heading above the content'])
    g.container('form', 'Form', ['names-row', 'group-email', 'group-password', 'group-confirm', 'terms', 'create'], 'US4', box=False,
                evidence=['five repeated label-field groups, a consent checkbox and a full-width submit button in one column'])
    g.container('names-row', 'Row', ['group-first', 'group-last'], 'US4', box=False, evidence=['two half-width groups side by side, 12 px apart'])
    for key in ('first', 'last', 'email', 'password', 'confirm'):
        g.container(f'group-{key}', 'FormGroup', [f'label-{key}', key], 'US4', box=False, evidence=['label 6 px above its field, left-aligned'])
    g.layouts += [
        dict(container='form', kind='VerticalLayout', evidence=['groups 80 px apart in one 436 px column'], assertFrom='US5'),
        dict(container='names-row', kind='HorizontalLayout', evidence=['two 212 px groups, 12 px apart, filling the column'], assertFrom='US5'),
    ]
    g.patterns = [
        dict(id='form-groups', members=['group-email', 'group-password', 'group-confirm'], outliers=[],
             commonGeometry=dict(width=436, height=62), commonSpacing=18,
             evidence=['three full-width groups of the same size and structure (label above a 38 px field), 18 px apart'], assertFrom='US10'),
        dict(id='half-groups', members=['group-first', 'group-last'], outliers=[],
             commonGeometry=dict(width=212, height=62), commonSpacing=12,
             evidence=['the two half-width groups repeat the full-width groups\' structure at half the width'], assertFrom='US10'),
    ]
    g.comment = '''    Synthetic golden "registration-form" (tasks.md T199; Golden Mock-up Test Matrix "Registration form": repeated form
    groups). A white card on a light page: a heading and a subtitle over a form of repeated label-above-field groups (first
    and last name side by side, then email with a placeholder, password and confirm password with masking dots), a terms
    checkbox (unchecked), a full-width primary "Create account" button, and a "Sign in instead" link below the form. Plain
    styled blocks on whole CSS px. Rendered once with `uxc golden render` at 1x (mockup.png) and 2x (mockup@2x.png) and
    committed; expected.json text boxes are measured from the 1x render.'''
    return g


def large_text_form():
    g = Golden('large-text-form', 'T199', '#ffffff')
    g.css += ['textarea { white-space: pre-wrap; resize: both; overflow: hidden; display: block; }']
    text_div(g, 'title', None, 80, 56, 500, 24, 28, 'Send us feedback', 700)
    g.el('form', None, 80, 112, 600, 410, tag='form')
    label(g, 'label-subject', 'form', 80, 112, 300, 'Subject')
    field(g, 'subject', 'form', 80, 134, 600, 'Login page loads slowly')
    label(g, 'label-message', 'form', 80, 196, 300, 'Message')
    message = ('Since the last update the login page takes\nabout ten seconds to load on my laptop.\n'
               'It happens in both Chrome and Firefox.\nThanks for looking into it.')
    g.el('message', 'form', 80, 218, 600, 240,
         f'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 10px 12px; font: 15px/22px {FONT}; color: {TEXT};',
         message, tag='textarea')
    scan(g, 'message-inner', 'message', 88, 222, 560, 110)   # the four lines, clear of the resize grip
    button(g, 'send', 'form', 80, 482, 160, 'Send feedback', h=40)
    # Beside it, a bordered panel of about the text area's size holding a heading and text: a container, not a text area.
    hx, hy = 760, 134
    g.el('help', None, hx, hy, 440, 230, 'background: #f8f9fa; border: 1px solid #dee2e6; border-radius: 8px;', tag='aside', border=1)
    text_div(g, 'help-title', 'help', hx + 24, hy + 24, 300, 18, 24, 'Before you write', 700)
    tips = ['Check the status page for known issues.', 'Include the browser and device you use.', 'We reply within two working days.']
    for i, tip in enumerate(tips, 1):
        text_div(g, f'tip-{i}', 'help', hx + 24, hy + 64 + 32 * (i - 1), 380, 15, 22, tip)
    g.el('status-link', 'help', hx + 24, hy + 176, 220, 22, f'font: 15px/22px {FONT}; color: {BLUE}; text-decoration: underline;', 'Open the status page')

    g.text_item('title', 'Heading', 'Send us feedback', 'US1', headingLevel=1)
    g.text_item('label-subject', 'Label', 'Subject', 'US1', labelFor='subject')
    g.control('subject', 'TextInput', 'US1', 'Login page loads slowly', ink='subject-inner', ink_field='valueBox')
    g.text_item('label-message', 'Label', 'Message', 'US1', labelFor='message')
    g.control('message', 'TextArea', 'US2', message, ink='message-inner', ink_field='valueBox',
              evidence=['a bordered white field holding four lines of text from its top-left corner', 'resize grip bottom-right', 'a label above it'])
    g.control('send', 'Button', 'US1', 'Send feedback', ink='send-inner', ink_field='textBox', variant='primary')
    g.text_item('help-title', 'Heading', 'Before you write', 'US4', headingLevel=2)
    for i, tip in enumerate(tips, 1):
        g.text_item(f'tip-{i}', 'Paragraph', tip, 'US4')
    g.text_item('status-link', 'Link', 'Open the status page', 'US2')

    page(g, ['title', 'form', 'help'])
    g.container('form', 'Form', ['label-subject', 'subject', 'label-message', 'message', 'send'], 'US4', box=False,
                evidence=['two labelled fields and a submit button in one 600 px column'])
    g.container('help', 'Panel', ['help-title', 'tip-1', 'tip-2', 'tip-3', 'status-link'], 'US4', title='help-title', notType=['TextArea'],
                evidence=['a large bordered #f8f9fa region holding a heading, three lines of text and a link: a container, not a text area',
                          'no field label above it; its text has heading-and-body structure, not a typed value'])
    g.layouts += [dict(container='form', kind='VerticalLayout', assertFrom='US5'),
                  dict(container='help', kind='VerticalLayout', assertFrom='US5')]
    g.comment = '''    Synthetic golden "large-text-form" (tasks.md T199; Golden Mock-up Test Matrix "Large text form": textarea vs
    container). A feedback form: a labelled single-line Subject field, a labelled 600x240 Message text area holding four
    lines of text (the native textarea's resize grip bottom-right) and a primary Send button; beside it a bordered #f8f9fa
    panel of about the text area's size (440x230 beside 600x240) holding a heading, three lines of text and a link, which is a container and must not
    be read as a text area. Plain styled blocks on whole CSS px. Rendered once with `uxc golden render` at 1x (mockup.png)
    and 2x (mockup@2x.png) and committed; expected.json text boxes are measured from the 1x render.'''
    return g


def radio_form():
    g = Golden('radio-form', 'T199', '#f3f4f6')
    g.css += CHOICE_CSS
    cx, cy, cw = 340, 120, 600
    g.el('card', None, cx, cy, cw, 502, CARD, tag='main', border=1)
    text_div(g, 'title', 'card', cx + 32, cy + 32, 400, 24, 28, 'Shipping options', 700)
    groups = [
        ('delivery', 'Delivery speed', cy + 84, 'vertical',
         [('standard', 'Standard (3-5 days)', False), ('express', 'Express (1-2 days)', True), ('overnight', 'Overnight', False)]),
        ('payment', 'Payment method', cy + 244, 'horizontal', [('card-pay', 'Card', True), ('paypal', 'PayPal', False), ('invoice', 'Invoice', False)]),
        ('gift', 'Gift wrapping', cy + 332, 'horizontal', [('gift-yes', 'Yes', False), ('gift-no', 'No', False)]),
    ]
    for key, legend, y, direction, options in groups:
        n = len(options)
        h = 32 + (36 * n - 20 if direction == 'vertical' else 16)
        g.el(f'{key}-group', 'card', cx + 32, y, 536, h, tag='fieldset', style='border: 0; padding: 0;')
        text_div(g, f'{key}-legend', f'{key}-group', cx + 32, y, 300, 16, 20, legend, 700)
        for i, (id_, text, on) in enumerate(options):
            x, oy = (cx + 32, y + 32 + 36 * i) if direction == 'vertical' else (cx + 32 + 120 * i, y + 32)
            choice(g, 'radio', id_, f'{key}-group', x, oy, text, on, label_width=8 * len(text) + 16 if direction == 'vertical' else 80)
    g.el('actions', 'card', cx + 32, cy + 430, 536, 40)
    button(g, 'back', 'actions', cx + 32, cy + 430, 100, 'Back', SECONDARY, h=40)
    button(g, 'continue', 'actions', cx + 468, cy + 430, 100, 'Continue', h=40)

    g.text_item('title', 'Heading', 'Shipping options', 'US1', headingLevel=1)
    for key, legend, _, _, options in groups:
        g.text_item(f'{key}-legend', 'Heading', legend, 'US4', headingLevel=2, role='legend')
        for id_, text, on in options:
            radio_item(g, id_, text, key, on)
    g.control('back', 'Button', 'US1', 'Back', ink='back-inner', ink_field='textBox', variant='secondary')
    g.control('continue', 'Button', 'US1', 'Continue', ink='continue-inner', ink_field='textBox', variant='primary')

    page(g, ['card'])
    g.container('card', 'Card', ['title', 'delivery-group', 'payment-group', 'gift-group', 'actions'], 'US4', title='title')
    for key, _, _, _, options in groups:
        g.container(f'{key}-group', 'Fieldset', [f'{key}-legend'] + [o[0] for o in options], 'US4', box=False, title=f'{key}-legend',
                    evidence=['a bold legend above a set of radio buttons, at most one of them selected'])
    g.container('actions', 'Row', ['back', 'continue'], 'US4', box=False, role='button-group')
    g.layouts += [
        dict(container='delivery-group', kind='VerticalLayout', evidence=['three radios 36 px apart on one left edge'], assertFrom='US5'),
        dict(container='payment-group', kind='HorizontalLayout', evidence=['three radios 120 px apart on one row'], assertFrom='US5'),
        dict(container='gift-group', kind='HorizontalLayout', assertFrom='US5'),
        dict(container='actions', kind='HorizontalLayout', alignment='space-between', assertFrom='US5'),
    ]
    g.comment = '''    Synthetic golden "radio-form" (tasks.md T199; Golden Mock-up Test Matrix "Radio form": selected/unselected states).
    A white card: a heading and three radio groups, each a bold legend above its options - Delivery speed (vertical, the
    second option selected), Payment method (horizontal, the first selected) and Gift wrapping (horizontal, none selected) -
    and a Back / Continue button row at the card's two edges. Radios are the controls gallery's drawing (a 16 px circle,
    selected: blue with a white dot). Plain styled blocks on whole CSS px. Rendered once with `uxc golden render` at 1x
    (mockup.png) and 2x (mockup@2x.png) and committed; expected.json text boxes are measured from the 1x render.'''
    return g


def checkbox_form():
    g = Golden('checkbox-form', 'T199', '#ffffff')
    g.css += CHOICE_CSS
    cx, cy, cw = 360, 80, 560
    g.el('card', None, cx, cy, cw, 464, CARD, tag='main', border=1)
    text_div(g, 'title', 'card', cx + 32, cy + 32, 460, 24, 28, 'Notification preferences', 700)
    g.el('alerts-group', 'card', cx + 32, cy + 84, 496, 148, tag='fieldset', style='border: 0; padding: 0;')
    text_div(g, 'alerts-legend', 'alerts-group', cx + 32, cy + 84, 300, 16, 20, 'Alerts', 700)
    choice(g, 'check', 'all-alerts', 'alerts-group', cx + 32, cy + 120, 'All alerts', on=True, mixed=True)
    alerts = [('alert-email', 'Email', True), ('alert-sms', 'SMS', False), ('alert-push', 'Push notifications', True)]
    for i, (id_, text, on) in enumerate(alerts, 1):
        choice(g, 'check', id_, 'alerts-group', cx + 60, cy + 120 + 32 * i, text, on)
    g.el('topics-group', 'card', cx + 32, cy + 268, 496, 116, tag='fieldset', style='border: 0; padding: 0;')
    text_div(g, 'topics-legend', 'topics-group', cx + 32, cy + 268, 300, 16, 20, 'Newsletter topics', 700)
    topics = [('topic-product', 'Product updates', False), ('topic-events', 'Events and webinars', True), ('topic-research', 'Research invitations', False)]
    for i, (id_, text, on) in enumerate(topics):
        choice(g, 'check', id_, 'topics-group', cx + 32, cy + 304 + 32 * i, text, on)
    button(g, 'save', 'card', cx + 32, cy + 402, 180, 'Save preferences', h=40)

    g.text_item('title', 'Heading', 'Notification preferences', 'US1', headingLevel=1)
    g.text_item('alerts-legend', 'Heading', 'Alerts', 'US4', headingLevel=2, role='legend')
    checkbox_item(g, 'all-alerts', 'All alerts', {'indeterminate': True},
                  evidence=['a filled box with a horizontal bar: some, not all, of the three alerts below it are checked'])
    for id_, text, on in alerts:
        checkbox_item(g, id_, text, {'checked': on})
    g.text_item('topics-legend', 'Heading', 'Newsletter topics', 'US4', headingLevel=2, role='legend')
    for id_, text, on in topics:
        checkbox_item(g, id_, text, {'checked': on})
    g.control('save', 'Button', 'US1', 'Save preferences', ink='save-inner', ink_field='textBox', variant='primary')

    page(g, ['card'])
    g.container('card', 'Card', ['title', 'alerts-group', 'topics-group', 'save'], 'US4', title='title')
    g.container('alerts-group', 'Fieldset', ['alerts-legend', 'all-alerts'] + [a[0] for a in alerts], 'US4', box=False, title='alerts-legend',
                evidence=['a legend, a parent checkbox and three checkboxes indented 28 px under it'])
    g.container('topics-group', 'Fieldset', ['topics-legend'] + [t[0] for t in topics], 'US4', box=False, title='topics-legend')
    g.layouts += [dict(container='alerts-group', kind='VerticalLayout', assertFrom='US5'),
                  dict(container='topics-group', kind='VerticalLayout', evidence=['three checkboxes 32 px apart on one left edge'], assertFrom='US5')]
    g.comment = '''    Synthetic golden "checkbox-form" (tasks.md T199; Golden Mock-up Test Matrix "Checkbox form": checked / unchecked /
    indeterminate). A white card: a heading and two groups. Alerts: a parent "All alerts" checkbox in the indeterminate state
    (blue, a white bar) over three indented children (Email checked, SMS unchecked, Push notifications checked). Newsletter
    topics: three checkboxes (unchecked, checked, unchecked). A primary Save button. Checkboxes are the controls gallery's
    drawing (a 16 px rounded box; checked: blue with a white tick). Plain styled blocks on whole CSS px. Rendered once with
    `uxc golden render` at 1x (mockup.png) and 2x (mockup@2x.png) and committed; expected.json text boxes are measured
    from the 1x render.'''
    return g


def settings_panel():
    g = Golden('settings-panel', 'T199', '#f3f4f6')
    g.css += CHOICE_CSS
    cx, cy, cw = 340, 60, 600
    rows = [('dark-mode', 'Dark mode', 'Use a dark colour scheme', False),
            ('notifications', 'Notifications', 'Get notified about new messages', True),
            ('updates', 'Automatic updates', 'Install updates when they are available', True),
            ('location', 'Location access', 'Let apps use your location', False),
            ('analytics', 'Usage analytics', 'Share anonymous usage data', True)]
    g.el('panel', None, cx, cy, cw, 88 + 72 * len(rows) + 16, CARD, tag='section', border=1)
    text_div(g, 'title', 'panel', cx + 24, cy + 28, 400, 24, 28, 'Settings', 700)
    for i, (key, name, description, on) in enumerate(rows):
        top = cy + 88 + 72 * i
        g.el(f'row-{key}', 'panel', cx + 1, top, cw - 2, 72, f'border-top: 1px solid {BORDER};')
        text_div(g, f'label-{key}', f'row-{key}', cx + 24, top + 15, 400, 15, 20, name, 600)
        text_div(g, f'desc-{key}', f'row-{key}', cx + 24, top + 39, 440, 13, 18, description, 400, MUTED)
        g.el(f'toggle-{key}', f'row-{key}', cx + cw - 24 - 34, top + 27, 34, 18, cls='toggle on' if on else 'toggle')

    g.text_item('title', 'Heading', 'Settings', 'US1', headingLevel=1)
    for key, name, description, on in rows:
        g.text_item(f'label-{key}', 'Label', name, 'US2', labelFor=f'toggle-{key}',
                    evidence=['the bold name at the left end of the toggle\'s row, 476 px from it'])
        g.text_item(f'desc-{key}', 'Paragraph', description, 'US2', describes=f'toggle-{key}')
        g.control(f'toggle-{key}', 'Toggle', 'US2', state={'on': on})

    page(g, ['panel'])
    g.container('panel', 'Panel', ['title'] + [f'row-{r[0]}' for r in rows], 'US4', title='title',
                evidence=['a white bordered panel holding a heading over five ruled rows'])
    for key, _, _, _ in rows:
        g.container(f'row-{key}', 'Row', [f'label-{key}', f'desc-{key}', f'toggle-{key}'], 'US4',
                    evidence=['a name over a description at the left, a toggle at the right, a 1 px rule above'])
    g.layouts += [dict(container='panel', kind='VerticalLayout', evidence=['five 72 px rows stacked under the heading'], assertFrom='US5')]
    g.patterns = [dict(id='setting-rows', members=[f'row-{r[0]}' for r in rows], outliers=[],
                       commonGeometry=dict(width=cw - 2, height=72), commonSpacing=0,
                       evidence=['five rows of the same size and structure (name, description, toggle), stacked edge to edge'], assertFrom='US10')]
    g.comment = '''    Synthetic golden "settings-panel" (tasks.md T199; Golden Mock-up Test Matrix "Settings panel": toggles and labels).
    A white panel on a light page: a heading over five 72 px rows separated by 1 px rules, each a bold name over a muted
    description at the left and a toggle at the right end of the row (on: blue track, white knob right; off: white track,
    grey knob left) - Dark mode off, Notifications on, Automatic updates on, Location access off, Usage analytics on. Each
    name labels the toggle at the far end of its row. Plain styled blocks on whole CSS px. Rendered once with
    `uxc golden render` at 1x (mockup.png) and 2x (mockup@2x.png) and committed; expected.json text boxes are measured from
    the 1x render.'''
    return g


def search_ui():
    g = Golden('search-ui', 'T199', '#ffffff')
    g.css += ['ol, li { list-style: none; padding: 0; }']
    g.el('header', None, 0, 0, 1280, 72, f'background: #ffffff; border-bottom: 1px solid {BORDER};', tag='header')
    text_div(g, 'brand', 'header', 32, 23, 120, 20, 26, 'Docs', 700)
    # The main search: a magnifier embedded at the left of the field, a placeholder after it, and a Search button.
    sx, sy, sw = 200, 17, 560
    g.el('search', 'header', sx, sy, sw, 38, FIELD + ' padding-left: 38px;', MAGNIFIER.format(x=12), border=1)
    g.el('search-text', 'search', sx + 38, sy, 300, 38, f'font: 15px/38px {FONT}; color: {MUTED};', 'Search the documentation')
    scan(g, 'search-icon-inner', 'search', sx + 9, sy + 7, 22, 24)
    scan(g, 'search-inner', 'search', sx + 34, sy + 4, sw - 42, 30)
    button(g, 'search-button', 'header', sx + sw + 12, sy, 100, 'Search')

    text_div(g, 'summary', None, 200, 100, 500, 14, 20, '3 results for "layout"', 400, MUTED)
    results = [('Grid layout', 'docs.example.com/layout/grid', 'Arrange content in rows and columns with a twelve-column grid.'),
               ('Flex utilities', 'docs.example.com/layout/flex', 'Align and distribute items along one axis.'),
               ('Breakpoints', 'docs.example.com/layout/breakpoints', 'Change the layout at the sm, md, lg and xl widths.')]
    g.el('results', None, 200, 140, 640, 96 * len(results), tag='ol')
    for i, (title, url, snippet) in enumerate(results, 1):
        top = 140 + 96 * (i - 1)
        g.el(f'result-{i}', 'results', 200, top, 640, 84, tag='li')
        g.el(f'result-{i}-title', f'result-{i}', 200, top, 400, 24, f'font: 18px/24px {FONT}; color: {BLUE}; text-decoration: underline;', title)
        text_div(g, f'result-{i}-url', f'result-{i}', 200, top + 30, 400, 13, 18, url, 400, '#198754')
        text_div(g, f'result-{i}-snippet', f'result-{i}', 200, top + 54, 620, 14, 20, snippet)

    # The filter: a field with the magnifier embedded at its right end.
    fx, fy, fw = 920, 140, 280
    label(g, 'label-filter', None, fx, 100, 240, 'Filter by section')
    g.el('filter', None, fx, fy, fw, 38, FIELD + f' color: {MUTED};', MAGNIFIER.format(x=fw - 2 - 12 - 16), border=1)
    g.el('filter-text', 'filter', fx + 12, fy, 200, 38, f'font: 15px/38px {FONT}; color: {MUTED};', 'Type to filter')
    scan(g, 'filter-inner', 'filter', fx + 8, fy + 4, fw - 48, 30)
    scan(g, 'filter-icon-inner', 'filter', fx + fw - 33, fy + 7, 24, 24)

    g.text_item('brand', 'Link', 'Docs', 'US4', role='brand')
    g.control('search', 'SearchInput', 'US2', None, ink='search-inner', ink_field='valueBox', placeholder='Search the documentation',
              evidence=['magnifier icon embedded at the left of the field, before the placeholder'])
    g.controls[-1]['_inks'] = [('iconBox', 'search-icon-inner')]
    g.control('search-button', 'Button', 'US1', 'Search', ink='search-button-inner', ink_field='textBox', variant='primary')
    g.text_item('summary', 'Paragraph', '3 results for "layout"', 'US1')
    for i, (title, url, snippet) in enumerate(results, 1):
        g.text_item(f'result-{i}-title', 'Link', title, 'US2')
        g.text_item(f'result-{i}-url', 'Paragraph', url, 'US1')
        g.text_item(f'result-{i}-snippet', 'Paragraph', snippet, 'US1')
    g.text_item('label-filter', 'Label', 'Filter by section', 'US1', labelFor='filter')
    g.control('filter', 'SearchInput', 'US2', None, ink='filter-inner', ink_field='valueBox', placeholder='Type to filter',
              evidence=['magnifier icon embedded at the right end of the field'])
    g.controls[-1]['_inks'] = [('iconBox', 'filter-icon-inner')]

    page(g, ['header', 'summary', 'results', 'label-filter', 'filter'])
    g.container('header', 'Toolbar', ['brand', 'search', 'search-button'], 'US4',
                evidence=['a full-width white bar with a 1 px rule below: brand, search field and button on one row'])
    g.container('results', 'List', [f'result-{i}' for i in range(1, len(results) + 1)], 'US4',
                evidence=['three results of the same structure (title link, url, snippet), 96 px apart'])
    for i in range(1, len(results) + 1):
        g.container(f'result-{i}', 'Row', [f'result-{i}-title', f'result-{i}-url', f'result-{i}-snippet'], 'US4', box=False)
    g.layouts += [dict(container='header', kind='HorizontalLayout', assertFrom='US5'),
                  dict(container='results', kind='VerticalLayout', evidence=['three 84 px results 12 px apart'], assertFrom='US5')]
    g.patterns = [dict(id='search-results', members=[f'result-{i}' for i in range(1, len(results) + 1)], outliers=[],
                       commonGeometry=dict(width=640, height=84), commonSpacing=12,
                       evidence=['three results of the same size and structure'], assertFrom='US10')]
    g.comment = '''    Synthetic golden "search-ui" (tasks.md T199; Golden Mock-up Test Matrix "Search UI": search input and embedded icon).
    A white header (brand, a 560 px search field with a magnifier embedded at its left before the placeholder, a primary
    Search button), a muted result summary, three results (an underlined title link, a green url, a snippet) and, at the
    right, a labelled filter field with the magnifier embedded at its right end. The magnifier is an SVG inside the field
    (not a separate control). Plain styled blocks on whole CSS px. Rendered once with `uxc golden render` at 1x
    (mockup.png) and 2x (mockup@2x.png) and committed; expected.json text boxes are measured from the 1x render.'''
    return g


GOLDENS = [registration_form, large_text_form, radio_form, checkbox_form, settings_panel, search_ui]

REVIEW = {
    'registration-form': 'To confirm: each label-field pair as a FormGroup (the two name groups in a Row), the three full-width groups as one repeated pattern, the password fields as PasswordInput, the terms checkbox unchecked, and "Sign in instead" as a Link outside the form.',
    'large-text-form': 'To confirm: the Message field as a TextArea holding four lines (valueBox measured clear of the resize grip), and the bordered #f8f9fa help box as a Panel container (never a TextArea) holding a heading, three paragraphs and a link.',
    'radio-form': 'To confirm: each legend as a level-2 Heading titling its Fieldset (there is no Legend type), the three groups\' selection states (express, card-pay, none in gift), and Back as a secondary button.',
    'checkbox-form': 'To confirm: "All alerts" indeterminate (the bar drawing) over its three indented children, each checkbox\'s checked state, and the legends as level-2 Headings titling Fieldsets.',
    'settings-panel': 'To confirm: each row\'s bold name as the Label of the toggle at the far right of its row (labelFor), each description as a Paragraph describing that toggle, the toggles\' on/off states, and the five rows as one repeated pattern.',
    'search-ui': 'To confirm: both fields as SearchInput with the embedded magnifier\'s iconBox (left in the header, right in the filter), the result titles as Links, the brand as a Link, and the results as a List of Rows.',
}


def main(mode):
    run(mode, GOLDENS, REVIEW, 'T199', 'Golden Mock-up Test Matrix')


if __name__ == '__main__':
    main(sys.argv[1])
