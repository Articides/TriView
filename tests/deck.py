"""Helpers for writing PowerPoint files by hand; the files go to the folder named on the command line."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ooxml import *

OUT = sys.argv[1]; os.makedirs(OUT, exist_ok=True)
E = 9525
P14 = 'xmlns:p14="http://schemas.microsoft.com/office/powerpoint/2010/main"'

def lvl(n, mar, ind, size, bullet='•', extra=''):
    bu = '<a:buNone/>' if not bullet else '<a:buFont typeface="Arial"/><a:buChar char="%s"/>' % bullet
    return '<a:lvl%dpPr marL="%d" indent="%d" algn="l" defTabSz="914400" rtl="0" eaLnBrk="1" latinLnBrk="0" hangingPunct="1"><a:lnSpc><a:spcPct val="90000"/></a:lnSpc><a:spcBef><a:spcPts val="%d"/></a:spcBef>%s<a:defRPr sz="%d" kern="1200"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mn-lt"/><a:ea typeface="+mn-ea"/><a:cs typeface="+mn-cs"/></a:defRPr></a:lvl%dpPr>' % (n, mar, ind, 1000 if n == 1 else 500, bu, size, n)

PLAIN = ''.join('<a:lvl%dpPr marL="%d" algn="l" defTabSz="914400" rtl="0" eaLnBrk="1" latinLnBrk="0" hangingPunct="1"><a:defRPr sz="1800" kern="1200"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mn-lt"/><a:ea typeface="+mn-ea"/><a:cs typeface="+mn-cs"/></a:defRPr></a:lvl%dpPr>' % (i, 457200 * (i - 1), i) for i in range(1, 10))
TX = ('<p:txStyles><p:titleStyle><a:lvl1pPr algn="l" defTabSz="914400" rtl="0" eaLnBrk="1" latinLnBrk="0" hangingPunct="1"><a:lnSpc><a:spcPct val="90000"/></a:lnSpc><a:spcBef><a:spcPct val="0"/></a:spcBef><a:buNone/><a:defRPr sz="4400" kern="1200"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mj-lt"/><a:ea typeface="+mj-ea"/><a:cs typeface="+mj-cs"/></a:defRPr></a:lvl1pPr></p:titleStyle><p:bodyStyle>'
      + lvl(1, 228600, -228600, 2800) + lvl(2, 685800, -228600, 2400) + lvl(3, 1143000, -228600, 2000) + lvl(4, 1600200, -228600, 1800) + lvl(5, 2057400, -228600, 1800) + '</p:bodyStyle><p:otherStyle><a:defPPr><a:defRPr lang="en-US"/></a:defPPr>' + PLAIN + '</p:otherStyle></p:txStyles>')
MAP = '<p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>'
OVR = '<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>'
ROOT = '<p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>'
count = [100]
def nid(): count[0] += 1; return count[0]
def xfrm(b, extra='', tag='a:xfrm'): return '' if b is None else '<%s%s><a:off x="%d" y="%d"/><a:ext cx="%d" cy="%d"/></%s>' % (tag, extra, round(b[0] * E), round(b[1] * E), round(b[2] * E), round(b[3] * E), tag)
def R(t, pr='', kids=''): return '<a:r><a:rPr lang="en-US" %s>%s</a:rPr><a:t>%s</a:t></a:r>' % (pr, kids, esc(t))
def Para(*runs, pr='', kids='', end=''): return '<a:p>%s%s%s</a:p>' % ('<a:pPr %s>%s</a:pPr>' % (pr, kids) if pr or kids else '', ''.join(r if r.startswith('<') else R(r) for r in runs), end)
def ph(type=None, idx=None, box=None, text='', body='', name=None, extra='', lst=''):
    a = (' type="%s"' % type if type else '') + (' idx="%s"' % idx if idx is not None else '')
    return '<p:sp><p:nvSpPr><p:cNvPr id="%d" name="%s"/><p:cNvSpPr><a:spLocks noGrp="1"/></p:cNvSpPr><p:nvPr><p:ph%s/></p:nvPr></p:nvSpPr><p:spPr>%s%s</p:spPr><p:txBody><a:bodyPr %s><a:normAutofit/></a:bodyPr><a:lstStyle>%s</a:lstStyle>%s</p:txBody></p:sp>' % (nid(), name or (type or 'body'), a, xfrm(box), extra, body, lst, text or '<a:p><a:endParaRPr lang="en-US"/></a:p>')
def sp(box, geom='rect', fill='', line='', text='', body='', style='', tb=False, x='', fx='', av='', fit='', nv='', lst=''):
    g = geom if geom.startswith('<') else '<a:prstGeom prst="%s"><a:avLst>%s</a:avLst></a:prstGeom>' % (geom, av)
    return '<p:sp><p:nvSpPr><p:cNvPr id="%d" name="Shape">%s</p:cNvPr><p:cNvSpPr%s/><p:nvPr/></p:nvSpPr><p:spPr>%s%s%s%s%s</p:spPr>%s%s</p:sp>' % (nid(), nv, ' txBox="1"' if tb else '', xfrm(box, x), g, fill, line, fx, style, '<p:txBody><a:bodyPr %s>%s</a:bodyPr><a:lstStyle>%s</a:lstStyle>%s</p:txBody>' % (body, fit, lst, text) if text else '')
def solid(c, mod=''): return '<a:solidFill><a:%s val="%s">%s</a:%s></a:solidFill>' % (('srgbClr', c, mod, 'srgbClr') if len(c) == 6 and c.upper() == c else ('schemeClr', c, mod, 'schemeClr'))
def ln(c='000000', w=1, more='', attr=''): return '<a:ln w="%d" %s>%s%s</a:ln>' % (w * 12700, attr, solid(c) if c else '<a:noFill/>', more)
NOLINE = '<a:ln><a:noFill/></a:ln>'
STY = '<p:style><a:lnRef idx="2"><a:schemeClr val="accent1"><a:shade val="50000"/></a:schemeClr></a:lnRef><a:fillRef idx="1"><a:schemeClr val="accent1"/></a:fillRef><a:effectRef idx="0"><a:schemeClr val="accent1"/></a:effectRef><a:fontRef idx="minor"><a:schemeClr val="lt1"/></a:fontRef></p:style>'
def style(line=2, fill=1, fx=0, c='accent1', font='lt1'): return STY.replace('idx="2"', 'idx="%d"' % line).replace('fillRef idx="1"', 'fillRef idx="%d"' % fill).replace('effectRef idx="0"', 'effectRef idx="%d"' % fx).replace('accent1', c).replace('"lt1"', '"%s"' % font)
def tb(box, *paras, body='wrap="square"', fit='<a:spAutoFit/>', **k): return sp(box, text=''.join(p if p.startswith('<a:p') else Para(p) for p in paras), body=body, tb=True, fit=fit, fill='<a:noFill/>', **k)
def cxn(box, geom='straightConnector1', line='', x='', av='', st=True): return '<p:cxnSp><p:nvCxnSpPr><p:cNvPr id="%d" name="Connector"/><p:cNvCxnSpPr/><p:nvPr/></p:nvCxnSpPr><p:spPr>%s<a:prstGeom prst="%s"><a:avLst>%s</a:avLst></a:prstGeom>%s</p:spPr>%s</p:cxnSp>' % (nid(), xfrm(box, x), geom, av, line, style(1, 0, 0, 'accent1', 'tx1') if st else '')
def pic(box, rid, x='', crop='', geom='rect', line='', fx='', blip=''): return '<p:pic><p:nvPicPr><p:cNvPr id="%d" name="Picture"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed="%s">%s</a:blip>%s<a:stretch><a:fillRect/></a:stretch></p:blipFill><p:spPr>%s<a:prstGeom prst="%s"><a:avLst/></a:prstGeom>%s%s</p:spPr></p:pic>' % (nid(), rid, blip, crop, xfrm(box, x), geom, line, fx)
def grp(box, child, *kids, x='', pr=''): return '<p:grpSp><p:nvGrpSpPr><p:cNvPr id="%d" name="Group"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr>%s%s</p:grpSpPr>%s</p:grpSp>' % (nid(), xfrm(box, x).replace('</a:xfrm>', '<a:chOff x="%d" y="%d"/><a:chExt cx="%d" cy="%d"/></a:xfrm>' % tuple(round(v * E) for v in child)), pr, ''.join(kids))
def frame(box, uri, inner): return '<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id="%d" name="Frame"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>%s<a:graphic><a:graphicData uri="%s">%s</a:graphicData></a:graphic></p:graphicFrame>' % (nid(), xfrm(box, tag='p:xfrm'), uri, inner)

class Deck:
    def __init__(self, w=1280, h=720, first=1):
        self.k = Pkg(); self.w = w; self.h = h; self.slides = []; self.first = first; self.sections = []; self.layouts = []; k = self.k
        k.rel('', 'officeDocument', 'ppt/presentation.xml'); self.main = 'ppt/presentation.xml'; self.m = 'ppt/slideMasters/slideMaster1.xml'
        k.rel(self.main, 'slideMaster', 'slideMasters/slideMaster1.xml'); k.rel(self.m, 'theme', '../theme/theme1.xml'); k.add('ppt/theme/theme1.xml', THEME, 'application/vnd.openxmlformats-officedocument.theme+xml')
        self.masterbg = '<p:bg><p:bgRef idx="1001"><a:schemeClr val="bg1"/></p:bgRef></p:bg>'; self.masterextra = ''
        self.title = self.layout('Title Slide', ph('ctrTitle', None, (160, 118, 960, 251), body='anchor="b"', lst='<a:lvl1pPr algn="ctr"><a:defRPr sz="6000"/></a:lvl1pPr>') + ph('subTitle', 1, (160, 378, 960, 174), lst='<a:lvl1pPr marL="0" indent="0" algn="ctr"><a:buNone/><a:defRPr sz="2400"/></a:lvl1pPr>'))
        self.content = self.layout('Title and Content', ph('title') + ph(None, 1) + self.foot())
        self.two = self.layout('Two Content', ph('title') + ph(None, 1, (88, 191, 544, 457)) + ph(None, 2, (648, 191, 544, 457)) + self.foot())
        self.only = self.layout('Title Only', ph('title') + self.foot())
        self.blank = self.layout('Blank', '')
    def foot(self): return ph('dt', 10) + ph('ftr', 11) + ph('sldNum', 12, text='<a:p><a:fld id="{B6F15528-21DE-4FAA-801E-634DDDAF4B2B}" type="slidenum"><a:rPr lang="en-US"/><a:t>‹#›</a:t></a:fld></a:p>')
    def layout(self, name, tree, extra='', bg='', ovr=OVR):
        n = len(self.layouts) + 1; p = 'ppt/slideLayouts/slideLayout%d.xml' % n; self.k.add(p, HEAD + '<p:sldLayout %s %s><p:cSld name="%s">%s<p:spTree>%s%s</p:spTree></p:cSld>%s</p:sldLayout>' % (NS, extra, name, bg, ROOT, tree, ovr), 'application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml')
        self.k.rel(p, 'slideMaster', '../slideMasters/slideMaster1.xml'); self.layouts.append(self.k.rel(self.m, 'slideLayout', '../slideLayouts/slideLayout%d.xml' % n)); return n
    def slide(self, layout, tree, bg='', attr='', ovr=OVR, notes=None, rels=()):
        n = len(self.slides) + 1; p = 'ppt/slides/slide%d.xml' % n; self.k.rel(p, 'slideLayout', '../slideLayouts/slideLayout%d.xml' % layout)
        ids = [self.k.rel(p, kind, target, *ext) for kind, target, *ext in rels]
        if callable(tree): tree = tree(*ids)
        self.k.add(p, HEAD + '<p:sld %s %s><p:cSld>%s<p:spTree>%s%s</p:spTree></p:cSld>%s</p:sld>' % (NS, attr, bg(*ids) if callable(bg) else bg, ROOT, tree, ovr), 'application/vnd.openxmlformats-officedocument.presentationml.slide+xml'); self.slides.append(self.k.rel(self.main, 'slide', 'slides/slide%d.xml' % n))
        if notes:
            q = 'ppt/notesSlides/notesSlide%d.xml' % n; self.k.rel(p, 'notesSlide', '../notesSlides/notesSlide%d.xml' % n); self.k.rel(q, 'slide', '../slides/slide%d.xml' % n); self.k.add(q, HEAD + '<p:notes %s><p:cSld><p:spTree>%s%s%s</p:spTree></p:cSld></p:notes>' % (NS, ROOT, ph('sldImg', None), ph('body', 1, text=''.join(Para(x) for x in notes))), 'application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml')
        return n
    def part(self, name, data, ctype=None): return self.k.add(name, data, ctype)
    def chart(self, xml):
        self.charts = getattr(self, 'charts', 0) + 1; n = '%s%d' % ('chart', self.charts); self.k.add('ppt/charts/%s.xml' % n, xml, 'application/vnd.openxmlformats-officedocument.drawingml.chart+xml'); return '../charts/%s.xml' % n
    def save(self, name, title='Test'):
        k = self.k; w, h = self.w, self.h; s = w / 1280.0
        k.add(self.m, HEAD + '<p:sldMaster %s><p:cSld>%s<p:spTree>%s%s%s</p:spTree></p:cSld>%s<p:sldLayoutIdLst>%s</p:sldLayoutIdLst>%s</p:sldMaster>' % (NS, self.masterbg, ROOT,
            ph('title', None, (88 * s, 38, 1104 * s, 139), body='vert="horz" lIns="91440" tIns="45720" rIns="91440" bIns="45720" rtlCol="0" anchor="ctr"') + ph('body', 1, (88 * s, 192, 1104 * s, 457), body='vert="horz" lIns="91440" tIns="45720" rIns="91440" bIns="45720" rtlCol="0"')
            + ph('dt', 2, (88 * s, 667, 288 * s, 38), body='anchor="ctr"', lst='<a:lvl1pPr algn="l"><a:defRPr sz="1200"><a:solidFill><a:schemeClr val="tx1"><a:tint val="75000"/></a:schemeClr></a:solidFill></a:defRPr></a:lvl1pPr>')
            + ph('ftr', 3, (424 * s, 667, 432 * s, 38), body='anchor="ctr"', lst='<a:lvl1pPr algn="ctr"><a:defRPr sz="1200"><a:solidFill><a:schemeClr val="tx1"><a:tint val="75000"/></a:schemeClr></a:solidFill></a:defRPr></a:lvl1pPr>')
            + ph('sldNum', 4, (904 * s, 667, 288 * s, 38), body='anchor="ctr"', lst='<a:lvl1pPr algn="r"><a:defRPr sz="1200"><a:solidFill><a:schemeClr val="tx1"><a:tint val="75000"/></a:schemeClr></a:solidFill></a:defRPr></a:lvl1pPr>'), self.masterextra, MAP, ''.join('<p:sldLayoutId id="%d" r:id="%s"/>' % (2147483649 + i, r) for i, r in enumerate(self.layouts)), TX), 'application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml')
        sec = '' if not self.sections else '<p:extLst><p:ext uri="{521415D9-36F7-43E2-AB2F-B90AF26B5E84}"><p14:sectionLst %s>%s</p14:sectionLst></p:ext></p:extLst>' % (P14, ''.join('<p14:section name="%s" id="{00000000-0000-0000-0000-00000000000%d}"><p14:sldIdLst>%s</p14:sldIdLst></p14:section>' % (n, i, ''.join('<p14:sldId id="%d"/>' % (255 + q) for q in l)) for i, (n, l) in enumerate(self.sections)))
        k.add(self.main, HEAD + '<p:presentation %s saveSubsetFonts="1" firstSlideNum="%d"><p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst><p:sldIdLst>%s</p:sldIdLst><p:sldSz cx="%d" cy="%d"/><p:notesSz cx="6858000" cy="9144000"/><p:defaultTextStyle><a:defPPr><a:defRPr lang="en-US"/></a:defPPr>%s</p:defaultTextStyle>%s</p:presentation>' % (NS, self.first, ''.join('<p:sldId id="%d" r:id="%s"/>' % (256 + i, r) for i, r in enumerate(self.slides)), w * E, h * E, PLAIN, sec), 'application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml')
        k.rel('', 'http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties', 'docProps/core.xml'); k.add('docProps/core.xml', HEAD + '<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title>%s</dc:title></cp:coreProperties>' % title, 'application/vnd.openxmlformats-package.core-properties+xml')
        k.save(os.path.join(OUT, name)); print(name, len(self.slides), 'slides')

IMG = 'ppt/media/image1.png'
def T(s): return ph('title', text=Para(s))
