"""The US4 synthetic goldens (tasks.md T107): form-card, data-table, navigation-screen, modal-dialog.

One layout model per golden produces its fixture.html and its expected.json, so the two cannot drift apart:

  python tools/golden/us4_goldens.py html     # writes tests/golden/synthetic/<name>/fixture.html
  uxc golden render tests/golden/synthetic/<name>/fixture.html --out tests/golden/synthetic/<name>/mockup.png
  python tools/golden/us4_goldens.py expect   # measures mockup.png, writes expected.json

Control and container boxes are the fixture's whole-px border boxes; text boxes (and valueBox/textBox) are the ink bounds
measured from the committed render. A text's scan region is its element grown by 3 px; a control's is its inside, inset
past the border and rounded corners. Measuring fails when ink touches the edge of a control's scan region.
"""
import hashlib
import json
import os
import sys
from collections import Counter

sys.path.insert(0, os.path.dirname(__file__))
from pngread import load  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
SYN = os.path.join(ROOT, 'tests', 'golden', 'synthetic')
TEXT = '#212529'
MUTED = '#6c757d'
BLUE = '#0d6efd'
FONT = 'Arial, Helvetica, sans-serif'


class Golden:
    def __init__(self, name, task_note, page_bg):
        self.name = name
        self.note = task_note
        self.page_bg = page_bg
        self.nodes = {}       # id -> node
        self.order = []
        self.controls = []    # expected controls (dicts), in order
        self.containers = []
        self.layouts = []
        self.css = []

    # A positioned element in page coordinates; `parent` nests it in the DOM (offsets computed).
    # `border` is the element's own border width on its top and left: absolutely positioned children are placed inside it.
    def el(self, id_, parent, x, y, w, h, style='', text='', tag='div', cls='', border=0):
        node = dict(id=id_, parent=parent, x=x, y=y, w=w, h=h, style=style, text=text, tag=tag, cls=cls, children=[], border=border)
        self.nodes[id_] = node
        self.order.append(id_)
        if parent:
            self.nodes[parent]['children'].append(id_)
        return node

    def html(self, comment):
        def render(id_, indent):
            n = self.nodes[id_]
            p = self.nodes[n['parent']] if n['parent'] else None
            px, py = (p['x'] + p['border'], p['y'] + p['border']) if p else (0, 0)
            style = f"left: {n['x'] - px}px; top: {n['y'] - py}px; width: {n['w']}px; height: {n['h']}px;" + (' ' + n['style'] if n['style'] else '')
            cls = f' class="{n["cls"]}"' if n['cls'] else ''
            inner = n['text']
            kids = ''.join(render(k, indent + 2) for k in n['children'])
            pad = ' ' * indent
            if kids:
                return f'{pad}<{n["tag"]} id="{id_}"{cls} style="{style}">{inner}\n{kids}{pad}</{n["tag"]}>\n'
            return f'{pad}<{n["tag"]} id="{id_}"{cls} style="{style}">{inner}</{n["tag"]}>\n'

        roots = ''.join(render(i, 2) for i in self.order if not self.nodes[i]['parent'])
        css = '\n'.join('    ' + c for c in self.css)
        return f'''<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="uxc-viewport" content="1280x800">
  <title>{self.name}</title>
  <!--
{comment}
  -->
  <style>
    html, body {{ margin: 0; padding: 0; }}
    body {{ width: 1280px; height: 800px; background: {self.page_bg}; font-family: {FONT}; color: {TEXT}; }}
    * {{ box-sizing: border-box; }}
    body *, body * * {{ position: absolute; margin: 0; white-space: nowrap; }}
{css}
  </style>
</head>
<body>
{roots}</body>
</html>
'''

    def box(self, id_):
        n = self.nodes[id_]
        return dict(x=n['x'], y=n['y'], width=n['w'], height=n['h'])

    # ---- expectations --------------------------------------------------------------------------------------------
    # `ink` = the node whose CSS box is scanned for the text's ink (the text itself, or a control's inside).
    def text_item(self, id_, type_, text, assert_from, ink=None, **extra):
        self.controls.append(dict(id=id_, type=type_, text=text, _ink=ink or id_, assertFrom=assert_from, **extra))

    def control(self, id_, type_, assert_from, text=None, ink=None, ink_field=None, **extra):
        d = dict(id=id_, type=type_)
        if text is not None:
            d['text'] = text
        d.update(extra)
        d['box'] = self.box(id_)
        if ink:
            d['_ink'] = ink
            d['_field'] = ink_field
        d['assertFrom'] = assert_from
        self.controls.append(d)

    def container(self, id_, type_, children, assert_from, box=True, **extra):
        d = dict(id=id_, type=type_, **extra)
        if box:
            d['box'] = self.box(id_) if isinstance(box, bool) else box
        d['children'] = children
        d['assertFrom'] = assert_from
        self.containers.append(d)


def text_div(g, id_, parent, x, y, w, size, line, text, weight=400, color=TEXT, align='left'):
    style = f'font: {weight} {size}px/{line}px {FONT}; color: {color};' + (f' text-align: {align};' if align != 'left' else '')
    return g.el(id_, parent, x, y, w, line, style, text)


# ======================================================================================================================
def form_card():
    g = Golden('form-card', 'T107', '#f3f4f6')
    cx, cy = 390, 120
    g.el('card', None, cx, cy, 500, 414, 'background: #ffffff; border: 1px solid #dee2e6; border-radius: 8px;', tag='main', border=1)
    text_div(g, 'title', 'card', cx + 32, cy + 32, 300, 24, 28, 'Contact details', 700)
    g.el('form', 'card', cx + 32, cy + 88, 436, 294, tag='form')
    field = 'background: #ffffff; border: 1px solid #ced4da; border-radius: 6px; padding: 0 12px; font: 15px/36px ' + FONT + ';'
    groups = [('name', 'Full name', 'Ada Lovelace', False), ('email', 'Email', 'ada@example.com', False), ('phone', 'Phone', '+44 20 7946 0000', True)]
    for i, (key, label, value, placeholder) in enumerate(groups):
        top = cy + 88 + 80 * i
        g.el(f'group-{key}', 'form', cx + 32, top, 436, 62)
        text_div(g, f'label-{key}', f'group-{key}', cx + 32, top, 200, 14, 18, label, 600)
        g.el(key, f'group-{key}', cx + 32, top + 24, 436, 38, field + (f' color: {MUTED};' if placeholder else f' color: {TEXT};'), value)
        g.el(f'{key}-inner', key, cx + 40, top + 28, 420, 30)   # scan region only (not rendered: empty, no style)
    g.el('actions', 'form', cx + 256, cy + 344, 212, 38)
    btn = 'border-radius: 6px; text-align: center; font: 600 15px/36px ' + FONT + ';'
    g.el('cancel', 'actions', cx + 256, cy + 344, 100, 38, 'background: #ffffff; border: 1px solid #6c757d; color: #6c757d; ' + btn, 'Cancel')
    g.el('save', 'actions', cx + 368, cy + 344, 100, 38, 'background: #0d6efd; border: 1px solid #0d6efd; color: #ffffff; ' + btn, 'Save')
    for b in ('cancel', 'save'):
        n = g.nodes[b]
        g.el(f'{b}-inner', b, n['x'] + 8, n['y'] + 4, n['w'] - 16, n['h'] - 8)

    g.text_item('title', 'Heading', 'Contact details', 'US1')
    for key, label, value, placeholder in groups:
        g.text_item(f'label-{key}', 'Label', label, 'US1', labelFor=key)
        extra = dict(placeholder=value) if placeholder else {}
        g.control(key, 'TextInput', 'US1', None if placeholder else value, ink=f'{key}-inner', ink_field='valueBox', **extra)
    g.control('cancel', 'Button', 'US1', 'Cancel', ink='cancel-inner', ink_field='textBox', variant='secondary')
    g.control('save', 'Button', 'US1', 'Save', ink='save-inner', ink_field='textBox', variant='primary')

    g.container('page', 'Page', ['card'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('card', 'Card', ['title', 'form'], 'US4', evidence=['1 px #dee2e6 border, radius 8 px, white on #f3f4f6', 'a heading above the content'])
    g.container('form', 'Form', ['group-name', 'group-email', 'group-phone', 'actions'], 'US4', box=False,
                evidence=['three repeated label-input groups and a button group in one column'])
    for key, _, _, _ in groups:
        g.container(f'group-{key}', 'FormGroup', [f'label-{key}', key], 'US4', box=False, evidence=['label 6 px above its input, left-aligned'])
    g.container('actions', 'Row', ['cancel', 'save'], 'US4', box=False, role='button-group',
                evidence=['two buttons on one row, right-aligned with the inputs, 12 px apart'])
    g.layouts += [
        dict(container='form', kind='VerticalLayout', evidence=['groups 80 px apart in one 436 px column'], assertFrom='US5'),
        dict(container='actions', kind='HorizontalLayout', alignment='end', assertFrom='US5'),
    ]
    g.comment = '''    Synthetic golden "form-card" (tasks.md T107; spec US4 Infer Containers and Hierarchical Structure, independent test;
    Golden Mock-up Test Matrix "Simple card"). A white card with a 1 px border on a light page holds a heading and a form:
    three repeated form groups (a label 6 px above a bordered input; the third input shows a placeholder) and a right-aligned
    Cancel/Save button group. Expected hierarchy: Card -> Heading + Form -> FormGroups(Label + Input) + button group.
    Every element is a plain styled block on whole CSS px (no native widgets). The mock-up is rendered once from this file
    with `uxc golden render` and committed; expected.json text boxes are measured from that render.'''
    return g


def data_table():
    g = Golden('data-table', 'T107', '#ffffff')
    text_div(g, 'title', None, 80, 56, 400, 24, 28, 'Recent orders', 700)
    tx, ty, tw = 80, 112, 1120
    rows = [('#1001', 'Ada Lovelace', '2026-09-01', 'Shipped', '£120.00'),
            ('#1002', 'Charles Babbage', '2026-09-02', 'Pending', '£89.50'),
            ('#1003', 'Grace Hopper', '2026-09-03', 'Delivered', '£240.00'),
            ('#1004', 'Alan Turing', '2026-09-04', 'Cancelled', '£15.99'),
            ('#1005', 'Katherine Johnson', '2026-09-05', 'Shipped', '£310.25')]
    head = ('Order', 'Customer', 'Date', 'Status', 'Amount')
    cols = [(16, 140, 'left'), (184, 260, 'left'), (480, 180, 'left'), (700, 160, 'left'), (920, 184, 'right')]
    keys = ('order', 'customer', 'date', 'status', 'amount')
    body_h = 41
    g.el('table', None, tx, ty, tw, 44 + body_h * len(rows), tag='section')
    g.el('header-row', 'table', tx, ty, tw, 44, 'background: #f8f9fa; border-bottom: 2px solid #dee2e6;')
    for (cx, cw, align), k, label in zip(cols, keys, head):
        text_div(g, f'h-{k}', 'header-row', tx + cx, ty + 12, cw, 14, 18, label, 600, align=align)
    for r, row in enumerate(rows, 1):
        top = ty + 44 + body_h * (r - 1)
        stripe = r % 2 == 1
        g.el(f'row-{r}', 'table', tx, top, tw, body_h, ('background: #f8f9fa; ' if stripe else 'background: #ffffff; ') + 'border-bottom: 1px solid #dee2e6;')
        for (cx, cw, align), k, value in zip(cols, keys, row):
            text_div(g, f'r{r}-{k}', f'row-{r}', tx + cx, top + 11, cw, 14, 18, value, align=align)

    g.text_item('title', 'Heading', 'Recent orders', 'US1')
    for k, label in zip(keys, head):
        g.text_item(f'h-{k}', 'Label', label, 'US4', role='columnheader')
    for r, row in enumerate(rows, 1):
        for k, value in zip(keys, row):
            g.text_item(f'r{r}-{k}', 'Paragraph', value, 'US4', role='cell', **({'align': 'end'} if k == 'amount' else {}))

    g.container('page', 'Page', ['title', 'table'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('table', 'Table', ['header-row'] + [f'row-{r}' for r in range(1, 6)], 'US4',
                evidence=['a header row on #f8f9fa over a 2 px rule', 'five 41 px rows with 1 px rules, alternate rows striped', 'five aligned columns'])
    g.container('header-row', 'Row', [f'h-{k}' for k in keys], 'US4', role='header')
    for r in range(1, 6):
        g.container(f'row-{r}', 'Row', [f'r{r}-{k}' for k in keys], 'US4', fill='#f8f9fa' if r % 2 == 1 else '#ffffff', striped=r % 2 == 1)
    g.layouts += [dict(container='table', kind='GridLayout', columns=5, evidence=['cells share column edges row to row; the amounts are right-aligned'], assertFrom='US5')]
    g.comment = '''    Synthetic golden "data-table" (tasks.md T107; spec US4; Golden Mock-up Test Matrix "Data table": rows, headers,
    alignment). A heading over a 1120 px table: a header row (bold, #f8f9fa, 2 px rule below) and five 41 px body rows with
    1 px rules, odd rows striped #f8f9fa; five columns whose cells share left edges row to row, the amounts right-aligned on
    a shared right edge. Plain styled blocks on whole CSS px. Rendered once with `uxc golden render` and committed;
    expected.json text boxes are measured from that render.'''
    return g


def navigation_screen():
    g = Golden('navigation-screen', 'T107', '#ffffff')
    g.el('navbar', None, 0, 0, 1280, 56, 'background: #212529;', tag='nav')
    text_div(g, 'brand', 'navbar', 24, 17, 90, 18, 22, 'Acme', 700, '#ffffff')
    links = [('nav-dashboard', 'Dashboard', 140, 90, '#ffffff', True), ('nav-projects', 'Projects', 250, 80, '#adb5bd', False), ('nav-reports', 'Reports', 350, 80, '#adb5bd', False)]
    for id_, label, x, w, color, active in links:
        text_div(g, id_, 'navbar', x, 19, w, 14, 18, label, 600 if active else 400, color)
    g.el('avatar', 'navbar', 1224, 12, 32, 32, 'background: #6c757d; border-radius: 50%; color: #ffffff; text-align: center; font: 600 12px/32px ' + FONT + ';', 'AL')

    g.el('sidebar', None, 0, 56, 240, 744, 'background: #f8f9fa; border-right: 1px solid #dee2e6;', tag='aside')
    items = ['Overview', 'Members', 'Billing', 'Settings']
    for i, label in enumerate(items):
        active = i == 0
        style = 'border-radius: 6px; padding-left: 12px; font: ' + ('600' if active else '400') + ' 14px/36px ' + FONT + '; color: ' + (BLUE if active else TEXT) + ';' + (' background: #e7f1ff;' if active else '')
        key = label.lower()
        g.el(f'side-{key}', 'sidebar', 12, 80 + 44 * i, 216, 36, style, label)
        g.el(f'side-{key}-inner', f'side-{key}', 20, 84 + 44 * i, 200, 28)

    g.el('main', None, 241, 56, 1039, 744, tag='main')
    text_div(g, 'title', 'main', 272, 80, 400, 24, 28, 'Project settings', 700)
    g.el('tabs', 'main', 272, 132, 976, 41, 'border-bottom: 1px solid #dee2e6;')
    tabs = [('tab-general', 'General', 272, 96, True), ('tab-access', 'Access', 368, 88, False), ('tab-integrations', 'Integrations', 456, 120, False)]
    for id_, label, x, w, active in tabs:
        style = 'text-align: center; font: ' + ('600' if active else '400') + ' 14px/38px ' + FONT + '; color: ' + (BLUE if active else MUTED) + ';' + (f' border-bottom: 2px solid {BLUE};' if active else '')
        g.el(id_, 'tabs', x, 132, w, 40, style, label)
        g.el(f'{id_}-inner', id_, x + 2, 134, w - 4, 34)
    g.el('empty', 'main', 272, 204, 976, 360, 'background: #f1f3f5; border-radius: 8px;')

    g.text_item('brand', 'Link', 'Acme', 'US4', role='brand')
    for id_, label, _, _, _, active in links:
        g.text_item(id_, 'Link', label, 'US4', **({'state': {'active': True}} if active else {}))
    g.control('avatar', 'Avatar', 'US4', 'AL')
    for i, label in enumerate(items):
        key = label.lower()
        extra = {'state': {'active': True}} if i == 0 else {}
        g.control(f'side-{key}', 'Link', 'US4', label, ink=f'side-{key}-inner', ink_field='textBox', role='menuitem', **extra)
    g.text_item('title', 'Heading', 'Project settings', 'US1')
    for id_, label, _, _, active in tabs:
        g.control(id_, 'Link', 'US4', label, ink=f'{id_}-inner', ink_field='textBox', role='tab', **({'state': {'active': True}} if active else {}))
    g.control('empty', 'Unknown', 'US4', role='empty',
              evidence=['a large #f1f3f5 rectangle with nothing inside', 'must not be classified a container for its size alone (US4 scenario 3)'])

    g.container('page', 'Page', ['navbar', 'sidebar', 'main'], 'US1', box=dict(x=0, y=0, width=1280, height=800))
    g.container('navbar', 'Navbar', ['brand', 'nav-dashboard', 'nav-projects', 'nav-reports', 'avatar'], 'US4',
                evidence=['full-width dark bar at the top', 'brand left, a row of links, an avatar right'])
    g.container('sidebar', 'Sidebar', [f'side-{x.lower()}' for x in items], 'US4',
                evidence=['full-height #f8f9fa column on the left with a 1 px right rule', 'a stack of menu items, the first highlighted'])
    g.container('main', 'Section', ['title', 'tabs', 'empty'], 'US4', box=False)
    g.container('tabs', 'Tabs', [t[0] for t in tabs], 'US4', evidence=['a row of labels on a 1 px rule; the active one blue and underlined 2 px'])
    g.layouts += [dict(container='navbar', kind='HorizontalLayout', assertFrom='US5'),
                  dict(container='sidebar', kind='VerticalLayout', assertFrom='US5'),
                  dict(container='tabs', kind='HorizontalLayout', assertFrom='US5')]
    g.comment = '''    Synthetic golden "navigation-screen" (tasks.md T107; spec US4; Golden Mock-up Test Matrix "Navigation screen":
    navbar/sidebar/tabs). A dark full-width navbar (brand, three links with the first active, an avatar), a light sidebar
    with four menu items (the first highlighted), and a main section with a heading, a row of three tabs (the first active:
    blue, underlined) and a large empty #f1f3f5 rectangle that holds nothing (US4 scenario 3: not a container for its size
    alone). Plain styled blocks on whole CSS px. Rendered once with `uxc golden render` and committed; expected.json text
    boxes are measured from that render.'''
    return g


def modal_dialog():
    g = Golden('modal-dialog', 'T107', '#ffffff')
    g.el('header', None, 0, 0, 1280, 64, 'background: #ffffff; border-bottom: 1px solid #dee2e6;', tag='header')
    text_div(g, 'inbox-title', 'header', 24, 20, 200, 20, 24, 'Inbox', 700)
    btn = 'border-radius: 6px; text-align: center; font: 600 15px/36px ' + FONT + ';'
    g.el('compose', 'header', 1136, 13, 120, 38, f'background: {BLUE}; border: 1px solid {BLUE}; color: #ffffff; ' + btn, 'Compose')
    g.el('compose-inner', 'compose', 1144, 17, 104, 30)
    g.el('inbox', None, 0, 65, 1280, 240, tag='ul')
    messages = [('Ada Lovelace', 'Notes on the Analytical Engine'), ('Charles Babbage', 'Difference engine: revised drawings'), ('Grace Hopper', 'Compiler meeting moved to Friday')]
    for i, (sender, subject) in enumerate(messages, 1):
        top = 65 + 72 * (i - 1)
        g.el(f'message-{i}', 'inbox', 0, top, 1280, 72, 'border-bottom: 1px solid #dee2e6;', tag='li')
        text_div(g, f'sender-{i}', f'message-{i}', 24, top + 14, 300, 15, 20, sender, 600)
        text_div(g, f'subject-{i}', f'message-{i}', 24, top + 38, 380, 14, 18, subject, 400, MUTED)
    g.el('backdrop', None, 0, 0, 1280, 800, 'background: rgba(0, 0, 0, 0.5);')
    mx, my = 440, 240
    g.el('modal', None, mx, my, 400, 232, 'background: #ffffff; border-radius: 8px; box-shadow: 0 8px 24px rgba(0, 0, 0, 0.2);', tag='section')
    text_div(g, 'modal-title', 'modal', mx + 24, my + 24, 300, 20, 24, 'Delete message?', 600)
    text_div(g, 'modal-body', 'modal', mx + 24, my + 64, 352, 15, 22, 'This message will be permanently deleted.')
    g.el('modal-actions', 'modal', mx + 168, my + 170, 208, 38)
    g.el('cancel', 'modal-actions', mx + 168, my + 170, 100, 38, 'background: #ffffff; border: 1px solid #6c757d; color: #6c757d; ' + btn, 'Cancel')
    g.el('cancel-inner', 'cancel', mx + 176, my + 174, 84, 30)
    g.el('delete', 'modal-actions', mx + 280, my + 170, 96, 38, 'background: #dc3545; border: 1px solid #dc3545; color: #ffffff; ' + btn, 'Delete')
    g.el('delete-inner', 'delete', mx + 288, my + 174, 80, 30)

    g.text_item('inbox-title', 'Heading', 'Inbox', 'US4', occludedBy='backdrop')
    g.control('compose', 'Button', 'US4', 'Compose', ink='compose-inner', ink_field='textBox', variant='primary', occludedBy='backdrop')
    for i, (sender, subject) in enumerate(messages, 1):
        g.text_item(f'sender-{i}', 'Paragraph', sender, 'US4', occludedBy='backdrop')
        g.text_item(f'subject-{i}', 'Paragraph', subject, 'US4', occludedBy='backdrop')
    g.control('backdrop', 'Unknown', 'US4', role='backdrop', opacity=0.5, colour='rgba(0, 0, 0, 0.5)', zOrder=1,
              evidence=['the whole page darkened to half its lightness', 'everything behind it shows through'])
    g.text_item('modal-title', 'Heading', 'Delete message?', 'US1')
    g.text_item('modal-body', 'Paragraph', 'This message will be permanently deleted.', 'US1')
    g.control('cancel', 'Button', 'US1', 'Cancel', ink='cancel-inner', ink_field='textBox', variant='secondary')
    g.control('delete', 'Button', 'US1', 'Delete', ink='delete-inner', ink_field='textBox', variant='danger')

    g.container('page', 'Page', ['header', 'inbox', 'backdrop', 'modal'], 'US1', box=dict(x=0, y=0, width=1280, height=800), zOrder=0)
    g.container('header', 'Toolbar', ['inbox-title', 'compose'], 'US4', zOrder=0, occludedBy='backdrop')
    g.container('inbox', 'List', [f'message-{i}' for i in range(1, 4)], 'US4', zOrder=0, occludedBy='backdrop')
    for i in range(1, 4):
        g.container(f'message-{i}', 'Row', [f'sender-{i}', f'subject-{i}'], 'US4', zOrder=0)
    g.container('modal', 'Modal', ['modal-title', 'modal-body', 'modal-actions'], 'US4', zOrder=2,
                evidence=['a white box over a semitransparent backdrop, with a drop shadow', 'a title, a message and a button row'])
    g.container('modal-actions', 'Row', ['cancel', 'delete'], 'US4', box=False, role='button-group', zOrder=2)
    g.layouts += [dict(container='inbox', kind='VerticalLayout', assertFrom='US5'), dict(container='modal-actions', kind='HorizontalLayout', alignment='end', assertFrom='US5'),
                  dict(id='modal-overlay', kind='AbsoluteOverlayLayout', children=['backdrop', 'modal'], evidence=['backdrop over the page, modal over the backdrop'], assertFrom='US5')]
    g.comment = '''    Synthetic golden "modal-dialog" (tasks.md T107; spec US4 scenario 5; Golden Mock-up Test Matrix "Modal dialog":
    z-order and backdrop). An inbox page (a header with a title and a Compose button, three message rows) under a
    semitransparent black backdrop (rgba 0,0,0,.5: everything behind shows through at half lightness), and over it a white
    modal with a shadow: a title, a message and a Cancel/Delete button row. z-order: page 0, backdrop 1, modal 2. Plain
    styled blocks on whole CSS px. Rendered once with `uxc golden render` and committed; expected.json text boxes are
    measured from that render.'''
    return g


GOLDENS = [form_card, data_table, navigation_screen, modal_dialog]

REVIEW = {
    'form-card': 'To confirm: the white bordered panel as a Card holding a Form, each label-input pair as a FormGroup, the Cancel/Save row as a Row (a horizontal layout row, data-model §8; there is no ButtonGroup type), and Cancel as a secondary (outline) button.',
    'data-table': 'To confirm: the header cells as Labels and the body cells as Paragraphs (cell text types are a judgement call), each row as a Row of the Table, odd rows striped, and the amounts right-aligned.',
    'navigation-screen': 'To confirm: the navbar, sidebar and tabs as containers; links, menu items and tabs typed Link with roles (there is no Tab or MenuItem type); the brand as a Link; the empty rectangle as Unknown rather than any container.',
    'modal-dialog': 'To confirm: the backdrop as an Unknown overlay region (opacity 0.5, zOrder 1) rather than a container, the dimmed page content as still present beneath it, the modal as a Modal (zOrder 2), and Delete as a danger button.',
}


def ink_box(px, b):
    """Tight bounds of the pixels in box b that differ from its commonest colour."""
    counts = Counter(px(x, y) for y in range(b['y'], b['y'] + b['height']) for x in range(b['x'], b['x'] + b['width']))
    bg = counts.most_common(1)[0][0]
    xs, ys = [], []
    for y in range(b['y'], b['y'] + b['height']):
        for x in range(b['x'], b['x'] + b['width']):
            if px(x, y) != bg:
                xs.append(x)
                ys.append(y)
    if not xs:
        raise SystemExit(f'no ink in {b}')
    if min(xs) == b['x'] or min(ys) == b['y'] or max(xs) == b['x'] + b['width'] - 1 or max(ys) == b['y'] + b['height'] - 1:
        raise SystemExit(f'ink touches the edge of its scan region {b}: something else is inside it')
    return dict(x=min(xs), y=min(ys), width=max(xs) - min(xs) + 1, height=max(ys) - min(ys) + 1), bg


def colour_box(px, hex_, b, tolerance=40):
    """Tight bounds of the pixels in box b within `tolerance` per channel of colour hex_ (anti-aliased edges excluded)."""
    want = tuple(int(hex_[i:i + 2], 16) for i in (1, 3, 5))
    xs, ys = [], []
    for y in range(b['y'], b['y'] + b['height']):
        for x in range(b['x'], b['x'] + b['width']):
            if all(abs(p - q) <= tolerance for p, q in zip(px(x, y), want)):
                xs.append(x)
                ys.append(y)
    if not xs:
        raise SystemExit(f'no {hex_} pixels in {b}')
    return dict(x=min(xs), y=min(ys), width=max(xs) - min(xs) + 1, height=max(ys) - min(ys) + 1)


def run(mode, goldens, review, task, story):
    """Writes each golden's fixture.html (mode html) or measures its mockup.png into expected.json (mode expect)."""
    for make in goldens:
        g = make()
        d = os.path.join(SYN, g.name)
        os.makedirs(d, exist_ok=True)
        if mode == 'html':
            # Scan-only helper nodes (*-inner) are dropped from the fixture: they are measurement regions, not elements.
            for id_ in [i for i in g.order if i.endswith('-inner')]:
                n = g.nodes[id_]
                g.nodes[n['parent']]['children'].remove(id_)
            open(os.path.join(d, 'fixture.html'), 'w', encoding='utf-8', newline='\n').write(g.html(g.comment))
            continue

        png = os.path.join(d, 'mockup.png')
        w, h, px = load(png)
        assert (w, h) == (1280, 800), (w, h)
        sha = 'sha256:' + hashlib.sha256(open(png, 'rb').read()).hexdigest()
        controls = []
        for c in g.controls:
            c = dict(c)
            ink = c.pop('_ink', None)
            field = c.pop('_field', None)
            colour = c.pop('_colour', None)
            for extra_field, extra_node in c.pop('_inks', []):   # further measured boxes (iconBox, labelBox, …): exact scan regions
                c[extra_field], _ = ink_box(px, g.box(extra_node))
                c['assertFrom'] = c.pop('assertFrom')
            if colour is not None:   # (hex, region): the box of that colour's pixels in the region (a clipped or rotated shape)
                c['box'] = colour_box(px, *colour)
            if ink is not None:
                scan = g.box(ink)
                if field is None:   # bare text: its glyphs may sit flush with its element's box, so scan 3 px around it
                    scan = dict(x=scan['x'] - 3, y=scan['y'] - 3, width=scan['width'] + 6, height=scan['height'] + 6)
                box, _ = ink_box(px, scan)
                if field is None:
                    c = {k: v for k, v in c.items() if k != 'assertFrom'} | {'box': box, 'assertFrom': c['assertFrom']}
                else:
                    a = c.pop('assertFrom')
                    c[field] = box
                    c['assertFrom'] = a
            controls.append(c)
        expected = {
            '$comment': [
                f"Ground truth for the synthetic golden '{g.name}' (tasks.md {task}; spec {story}).",
                "Boxes are in source pixels of mockup.png, rendered from fixture.html by 'uxc golden render': control and container boxes are",
                "the fixture's whole-px border boxes; text boxes (and valueBox/textBox) are ink bounds MEASURED from the PNG (pixels differing",
                "from the commonest colour of the element's box). Matching uses IoU >= 0.7. Generated with fixture.html by",
                "tools/golden/" + os.path.basename(sys.argv[0]) + " from one layout model, so fixture and expectations share one source.",
            ],
            'review': {'status': 'draft', 'draftedBy': 'Claude (measured from the render, 2026-10-07)', 'confirmedBy': None, 'note': 'Boxes are exact by construction. ' + review[g.name]},
            'source': {'fixture': 'fixture.html', 'mockup': 'mockup.png', 'width': 1280, 'height': 800, 'scaleFactor': 1,
                       'renderedWith': 'uxc golden render, Chrome for Testing 153.0.8010.52', 'renderedOn': 'win-x64', 'mockupSha256': sha},
            'controls': controls,
            'containers': g.containers,
            'layouts': g.layouts,
            **({'relations': g.relations} if getattr(g, 'relations', None) else {}),
            **({'patterns': g.patterns} if getattr(g, 'patterns', None) else {}),   # US10 (T162)
            **({'tokens': g.tokens} if getattr(g, 'tokens', None) else {}),
            **({'inconsistent': g.inconsistent} if getattr(g, 'inconsistent', None) else {}),
            'metrics': {'minSimilarity': 0.99, 'snapshotSimilarity': 0.999, 'maxComponentErrors': {'missingRegion': 0.0}},
        }
        text = json.dumps(expected, indent=2, ensure_ascii=False)
        open(os.path.join(d, 'expected.json'), 'w', encoding='utf-8', newline='\n').write(text + '\n')
        print(g.name, len(controls), 'controls', len(g.containers), 'containers')


def main(mode):
    run(mode, GOLDENS, REVIEW, 'T107', 'US4 Infer Containers and Hierarchical Structure')


if __name__ == '__main__':
    main(sys.argv[1])
