"""Writes the three example files: python gen_samples.py <folder>"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import worddoc as w, deck as s
from ooxml import scene, series, axes, chart, HEAD, esc
from pdfwriter import Pdf, Name

folder = sys.argv[1]; picture = scene(720, 480)
months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun']; rain = [78, 61, 55, 42, 50, 66]; sun = [52, 74, 118, 166, 201, 214]
AX = '<c:axId val="111"/><c:axId val="222"/>'
def columns(*data): return '<c:barChart><c:barDir val="col"/><c:grouping val="clustered"/><c:varyColors val="0"/>%s<c:gapWidth val="80"/>%s</c:barChart>' % (''.join(series(i, n, months, v) for i, (n, v) in enumerate(data)), AX)
def straight(x): return x.replace('</c:val></c:ser>', '</c:val><c:smooth val="0"/></c:ser>')
def curve(i, name, v): return '<c:lineChart><c:grouping val="standard"/><c:varyColors val="0"/>%s<c:marker val="1"/>%s</c:lineChart>' % (straight(series(i, name, months, v, '<c:spPr><a:ln w="28575" cap="rnd"><a:solidFill><a:schemeClr val="accent2"/></a:solidFill><a:round/></a:ln></c:spPr>')), AX)

# ------------------------------------------------------------------ Word
r, P, TAB, CM = w.r, w.P, w.TAB, w.CM
d = w.Doc(); a = d.add; web = d.p.rel(d.main, 'hyperlink', 'https://example.com/', True)
d.sect = '<w:headerReference w:type="default" r:id="%s"/><w:footerReference w:type="default" r:id="%s"/>' % (
    d.part('header', P('TriView', TAB, TAB, 'Example document', style='Header', pr='<w:pBdr><w:bottom w:val="single" w:sz="6" w:space="4" w:color="8EAADB"/></w:pBdr>'), 1),
    d.part('footer', P(TAB, 'Page ', w.field('PAGE', '1'), ' of ', w.field('NUMPAGES', '2'), style='Footer'), 2)) + d.sect
note = lambda n: '<w:r><w:rPr><w:rStyle w:val="FootnoteReference"/></w:rPr><w:footnoteReference w:id="%d"/></w:r>' % n
d.note(r(' Notes like this one stay at the bottom of the page on which they are mentioned.'), 1)
photo = w.anchor(w.pic(d.image(picture), 6 * CM, 4 * CM), w.U_PIC, 6 * CM, 4 * CM, h='<wp:align>right</wp:align>', v='<wp:posOffset>60000</wp:posOffset>', dist=(60000, 160000))
a(P('A Word document in TriView', style='Title'), P('This page shows what a Word document can contain.', pr='<w:spacing w:after="240"/>'))
a(P('Text and pictures', style='Heading1'))
a(P(photo, 'Text can be ', r('bold', '<w:b/>'), ', ', r('italic', '<w:i/>'), ', ', r('underlined', '<w:u w:val="single"/>'), ', ', r('colored', '<w:color w:val="C00000"/>'), ' or ', r('marked', '<w:highlight w:val="yellow"/>'),
    '. It flows around pictures, and the lines of long paragraphs can end evenly on both sides.', note(1), pr='<w:jc w:val="both"/>'))
a(P('Select any text with the mouse and copy it with Ctrl+C. Press Ctrl+F to search. Links work too: this one leads to ', w.link(web, r('example.com', '<w:rStyle w:val="Hyperlink"/>')), '.', pr='<w:jc w:val="both"/>'))
a(P('Lists', style='Heading1'), w.li(1, 0, 'Bullets,'), w.li(1, 1, 'also on a second level,'), w.li(2, 0, 'numbers,'), w.li(2, 0, 'and more numbers.'))
rows = [('Month', 'Rain in mm', 'Sun in hours')] + [(m, str(x), str(y)) for m, x, y in zip(months, rain, sun)]
right = '<w:jc w:val="right"/>'
a(P('A table', style='Heading1', pr='<w:spacing w:before="240" w:after="120"/>'), w.table([3000, 3000, 3000], [w.tr(w.cell(3000, P(m)), w.cell(3000, P(x, pr=right)), w.cell(3000, P(y, pr=right))) for m, x, y in rows], 'GridTable4-Accent1'))
d.p.add('word/charts/chart1.xml', chart(columns(('Rain in mm', rain)) + curve(1, 'Sun in hours', sun) + axes(), 'Rain and sun'), 'application/vnd.openxmlformats-officedocument.drawingml.chart+xml')
a(P('A chart', style='Heading1', pr='<w:pageBreakBefore/>'), P(w.inline('<c:chart r:id="%s"/>' % d.p.rel(d.main, 'chart', 'charts/chart1.xml'), w.U_CH, 16 * CM, 8 * CM), pr='<w:jc w:val="center"/>'))
m = lambda t: '<m:r><w:rPr><w:rFonts w:ascii="Cambria Math" w:hAnsi="Cambria Math"/></w:rPr><m:t xml:space="preserve">%s</m:t></m:r>' % esc(t)
a(P('A formula', style='Heading1'), P('The two solutions of a quadratic equation:'))
a('<w:p><m:oMathPara><m:oMath>%s<m:f><m:num>%s<m:rad><m:radPr><m:degHide m:val="1"/></m:radPr><m:deg/><m:e><m:sSup><m:e>%s</m:e><m:sup>%s</m:sup></m:sSup>%s</m:e></m:rad></m:num><m:den>%s</m:den></m:f></m:oMath></m:oMathPara></w:p>' % (m('x='), m('\u2212b\u00b1'), m('b'), m('2'), m('\u22124ac'), m('2a')))
box = lambda t, geom, x, c: w.shape(geom, 4 * CM, int(1.8 * CM), '<a:solidFill><a:schemeClr val="%s"/></a:solidFill>' % c, '<a:ln><a:noFill/></a:ln>', P(r(t, '<w:b/><w:color w:val="FFFFFF"/>'), pr='<w:spacing w:after="0"/><w:jc w:val="center"/>'), x=x)
a(P('Shapes', style='Heading1', pr='<w:spacing w:before="240" w:after="120"/>'), P(*[w.inline(box(t, g, 0, c), w.U_WPS, 4 * CM, int(1.8 * CM)) + r('  ') for t, g, c in (('Open', 'homePlate', 'accent1'), ('Read', 'roundRect', 'accent6'), ('Print', 'ellipse', 'accent2'))], pr='<w:jc w:val="center"/>'))
d.save('Example document.docx')

# ------------------------------------------------------------------ PowerPoint
R, Para, ph, sp, solid, tb = s.R, s.Para, s.ph, s.sp, s.solid, s.tb
d = s.Deck(); d.part(s.IMG, picture); white = solid('FFFFFF')
d.masterextra = sp((0, 0, 1280, 12), 'rect', solid('accent1'), s.NOLINE)
foot = ph('sldNum', 12, text='<a:p><a:fld id="{B6F15528-21DE-4FAA-801E-634DDDAF4B2B}" type="slidenum"><a:rPr lang="en-US"/><a:t>1</a:t></a:fld></a:p>')
d.slide(d.title, ph('ctrTitle', text=Para(R('A presentation in TriView', 'b="1"', white))) + ph('subTitle', 1, text=Para(R('Press F5 to show it on the full screen', '', white))),
    bg='<p:bg><p:bgPr><a:gradFill rotWithShape="1"><a:gsLst><a:gs pos="0"><a:srgbClr val="1F3864"/></a:gs><a:gs pos="100000"><a:srgbClr val="4472C4"/></a:gs></a:gsLst><a:lin ang="2700000" scaled="0"/></a:gradFill><a:effectLst/></p:bgPr></p:bg>', attr='showMasterSp="0"',
    notes=['These are the notes for the speaker.', 'Each slide can have its own.'])
d.slide(d.content, s.T('Moving through the slides') + ph(None, 1, text=''.join(Para(t, pr='lvl="%d"' % l if l else '') for t, l in [('F5 starts the full-screen show', 0), ('Esc ends it again', 1), ('Arrow keys or a mouse click go on to the next slide', 0), ('Typing a number and Enter jumps to that slide', 0), ('B makes the screen black, W makes it white; a click brings the slide back', 0)])) + foot, notes=['The same keys are used in PowerPoint.'])
steps = ''.join(sp((88 + 360 * i, 480, 384, 110), 'homePlate' if i == 0 else 'chevron', solid(c), s.NOLINE, Para(R(t, 'sz="2400" b="1"', white), pr='algn="ctr"'), 'anchor="ctr"') for i, (t, c) in enumerate([('Open', 'accent1'), ('Read', 'accent6'), ('Present', 'accent2')]))
shadow = '<a:effectLst><a:outerShdw blurRad="152400" dist="50800" dir="2700000"><a:srgbClr val="000000"><a:alpha val="40000"/></a:srgbClr></a:outerShdw></a:effectLst>'
d.slide(d.only, s.T('Pictures and shapes') + s.pic((88, 180, 390, 260), 'rId2', geom='roundRect', fx=shadow) + s.pic((530, 180, 260, 260), 'rId2', crop='<a:srcRect l="33333"/>', geom='ellipse', line=s.ln('ED7D31', 4))
    + sp((860, 180, 260, 260), 'star5', '<a:gradFill><a:gsLst><a:gs pos="0"><a:srgbClr val="FFE699"/></a:gs><a:gs pos="100000"><a:srgbClr val="FFC000"/></a:gs></a:gsLst><a:lin ang="5400000" scaled="0"/></a:gradFill>', s.ln('BF9000', 2)) + steps + foot, rels=[('image', '../media/image1.png')], notes=['One picture, shown twice in different frames.'])
c = d.chart(chart(columns(('Rain in mm', rain)) + curve(1, 'Sun in hours', sun) + axes(), None, 'b', extra='<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz="1600"/></a:pPr><a:endParaRPr lang="en-US"/></a:p></c:txPr>'))
d.slide(d.only, lambda k: s.T('A chart') + s.frame((88, 170, 1104, 480), 'http://schemas.openxmlformats.org/drawingml/2006/chart', '<c:chart r:id="%s"/>' % k) + foot, rels=[('chart', c)], notes=['Columns and a line together in one chart.'])
cell = lambda t, al: '<a:tc><a:txBody><a:bodyPr/><a:lstStyle/>%s</a:txBody><a:tcPr anchor="ctr"/></a:tc>' % Para(R(t, 'sz="2000"'), pr='algn="%s"' % al)
grid = '<a:tbl><a:tblPr firstRow="1" bandRow="1"><a:tableStyleId>{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}</a:tableStyleId></a:tblPr><a:tblGrid>%s</a:tblGrid>%s</a:tbl>' % (''.join('<a:gridCol w="%d"/>' % (368 * s.E) for _ in range(3)), ''.join('<a:tr h="%d">%s</a:tr>' % (60 * s.E, ''.join(cell(t, 'l' if i == 0 else 'r') for i, t in enumerate(row))) for row in rows))
d.slide(d.only, s.T('A table') + s.frame((88, 190, 1104, 420), 'http://schemas.openxmlformats.org/drawingml/2006/table', grid) + foot, notes=['The last slide.'])
d.save('Example slides.pptx', 'Example slides')

# ------------------------------------------------------------------ PDF
p = Pdf(); p.info = {'Title': 'A PDF file in TriView'}
fonts = {'F': p.font(), 'B': p.font('Helvetica-Bold'), 'T': p.font('Times-Roman'), 'I': p.font('Times-Italic'), 'C': p.font('Courier')}
def rgb(h, op='rg'): return '%.3f %.3f %.3f %s\n' % (int(h[:2], 16) / 255, int(h[2:4], 16) / 255, int(h[4:], 16) / 255, op)
def text(font, size, x, y, t, color='222222'): return rgb(color) + 'BT /%s %g Tf %g %g Td (%s) Tj ET\n' % (font, size, x, y, t.replace('\\', '\\\\').replace('(', '\\(').replace(')', '\\)'))
def lines(font, size, x, y, step, *t): return ''.join(text(font, size, x, y - i * step, l) for i, l in enumerate(t))
def top(title, n): return rgb('4472C4') + '0 780 612 12 re f\n' + text('B', 26, 72, 700, title, '1F3864') + text('F', 9, 72, 40, 'TriView example', '777777') + text('F', 9, 500, 40, 'Page %d of 3' % n, '777777')
one = p.page(top('A PDF file in TriView', 1) + lines('T', 13, 72, 660, 19, 'This file has three pages, and a table of contents that TriView shows in the bar on the left.',
    'You can select this text, copy it, and search it with Ctrl+F. Hold Ctrl and turn the mouse', 'wheel to make the page larger: letters and lines stay sharp at every size.') + text('B', 16, 72, 560, 'Where to go', '1F3864')
    + text('F', 13, 72, 530, 'Page 2: curves and colors', '0563C1') + text('F', 13, 72, 506, 'Page 3: numbers', '0563C1') + text('F', 13, 72, 482, 'A web page: example.com', '0563C1')
    + rgb('0563C1', 'RG') + '0.6 w ' + ''.join('72 %g m %g %g l S ' % (y, x, y) for y, x in ((527.5, 222.3), (503.5, 171), (479.5, 225.2))) + '\n' + text('I', 13, 72, 430, 'A click on one of the blue lines takes you there. Alt and the left arrow key bring you back.')
    + 'q 72 90 468 290 re W n /Sky sh Q\n' + ''.join(rgb(c) + '72 90 m 72 %g l %s 540 90 l f\n' % (y0, ''.join('%.2f %.2f l ' % (72 + x, 90 + (y0 - 90) * (1 + 0.28 * math.sin(x / f + g))) for x in range(0, 469, 3))) for y0, f, g, c in ((190, 60.0, 1.0, '7FA8D1'), (160, 45.0, 2.5, '5B86B8'), (130, 70.0, 0.3, '2F5E93'))),
    {'Font': fonts, 'Shading': {'Sky': p.add({'ShadingType': 2, 'ColorSpace': Name('DeviceRGB'), 'Coords': [0, 380, 0, 90], 'Extend': [True, True], 'Function': {'FunctionType': 2, 'Domain': [0, 1], 'N': 1, 'C0': [0.36, 0.58, 0.86], 'C1': [1, 0.87, 0.68]}})}}, (612, 792))
def petal(i, n, cx, cy, size):
    t = 2 * math.pi * i / n; q = lambda r, da: (cx + size * r * math.cos(t + da), cy + size * r * math.sin(t + da)); pts = [q(0.6, 0.55), q(1.0, 0.25), q(1.0, 0), q(1.0, -0.25), q(0.6, -0.55), (cx, cy)]
    h = i / n * 6; k = [max(0, min(1, abs((h + o) % 6 - 3) - 1)) for o in (0, 4, 2)]
    return '%.3f %.3f %.3f rg %.2f %.2f m ' % (*k, cx, cy) + ' '.join('%.2f %.2f' % v for v in pts[:3]) + ' c ' + ' '.join('%.2f %.2f' % v for v in pts[3:]) + ' c f\n'
dashes = ''.join('%g w [%s] 0 d 72 %g m 540 %g l S\n' % (wd, ds, y, y) for wd, ds, y in ((0.5, '', 170), (1, '', 155), (2, '6 4', 140), (3, '0.01 6', 125), (4, '14 5 0.01 5', 108)))
two = p.page(top('Curves and colors', 2) + lines('T', 13, 72, 660, 19, 'Every petal is a see-through curve. Where they lie over each other, their colors mix.') + 'q /Glass gs\n' + ''.join(petal(i, 24, 306, 420, 200) for i in range(24)) + 'Q\n'
    + 'q 1 J ' + rgb('1F3864', 'RG') + dashes + 'Q\n', {'Font': fonts, 'ExtGState': {'Glass': {'ca': 0.45}}}, (612, 792))
bars = ''.join(rgb('E9EEF7' if i % 2 == 0 else 'FFFFFF') + '72 %g 468 26 re f\n' % (590 - 26 * i) + text('F', 12, 84, 599 - 26 * i, n) + text('F', 12, 150, 599 - 26 * i, '%d mm' % v) + rgb('4472C4') + '220 %g %g 12 re f\n' % (597 - 26 * i, v * 3.8) for i, (n, v) in enumerate(zip(months, rain)))
three = p.page(top('Numbers', 3) + lines('T', 13, 72, 660, 19, 'Rain in the first half of the year, as a table with bars:') + rgb('1F3864') + '72 616 468 26 re f\n' + text('B', 12, 84, 625, 'Month', 'FFFFFF') + text('B', 12, 150, 625, 'Rain', 'FFFFFF') + bars
    + lines('C', 11, 72, 400, 16, 'Typewriter letters all have the same width,', 'iiii', 'mmmm', 'so that columns line up without a table.'), {'Font': fonts}, (612, 792))
go = lambda page: [page, Name('XYZ'), 0, 792, None]
p.objs[one.n]['Annots'] = [p.add({'Type': Name('Annot'), 'Subtype': Name('Link'), 'Rect': [72, y - 5, 240, y + 13], 'Border': [0, 0, 0], **t}) for y, t in ((530, {'Dest': go(two)}), (506, {'Dest': go(three)}), (482, {'A': {'S': Name('URI'), 'URI': 'https://example.com/'}}))]
root = p.add(None); marks = [p.add(None) for _ in range(3)]; p.set(root, {'Type': Name('Outlines'), 'First': marks[0], 'Last': marks[2], 'Count': 3})
for i, (t, page) in enumerate((('Welcome', one), ('Curves and colors', two), ('Numbers', three))):
    e = {'Title': t, 'Parent': root, 'Dest': go(page)}
    if i > 0: e['Prev'] = marks[i - 1]
    if i < 2: e['Next'] = marks[i + 1]
    p.set(marks[i], e)
p.cat['Outlines'] = root
p.save(os.path.join(folder, 'Example.pdf'))
