# Files with things nested far deeper than anybody would: python tests/gen_deep.py <folder with docx and pptx test files> <out folder>
import sys, zipfile, os, zlib
src, out = sys.argv[1], sys.argv[2]; os.makedirs(out, exist_ok=True)

def swap(base, part, xml, name):
    z = zipfile.ZipFile(base); o = zipfile.ZipFile(os.path.join(out, name), 'w', zipfile.ZIP_DEFLATED)
    for n in z.namelist(): o.writestr(n, xml if n == part else z.read(n))
    o.close()

NS = ('xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" '
      'xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:wpg="http://schemas.microsoft.com/office/word/2010/wordprocessingGroup" xmlns:wps="http://schemas.microsoft.com/office/word/2010/wordprocessingShape" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"')
T = '<w:r><w:t>innermost</w:t></w:r>'
def word(body, name): swap(src + '/docx/01_text.docx', 'word/document.xml', '<?xml version="1.0" encoding="UTF-8"?><w:document %s><w:body><w:p><w:r><w:t>before</w:t></w:r></w:p>%s<w:p><w:r><w:t>after</w:t></w:r></w:p><w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1000" w:right="1000" w:bottom="1000" w:left="1000" w:header="500" w:footer="500" w:gutter="0"/></w:sectPr></w:body></w:document>' % (NS, body), name)
def nest(a, b, n, inner): return a * n + inner + b * n

for n in (90, 20000):
    word(nest('<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w="9000"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:tcW w:w="9000" w:type="dxa"/></w:tcPr>', '<w:p/></w:tc></w:tr></w:tbl>', n, '<w:p>' + T + '</w:p>'), 'tables_%d.docx' % n)
    word(nest('<w:sdt><w:sdtContent>', '</w:sdtContent></w:sdt>', n, '<w:p>' + T + '</w:p>'), 'controls_%d.docx' % n)
    word('<w:p>' + nest('<w:ins w:id="1"><w:hyperlink w:anchor="x">', '</w:hyperlink></w:ins>', n, T) + '</w:p>', 'inline_%d.docx' % n)
    word('<w:p><m:oMath>' + nest('<m:f><m:num><m:r><m:t>1</m:t></m:r></m:num><m:den>', '</m:den></m:f>', n, '<m:r><m:t>x</m:t></m:r>') + '</m:oMath></w:p>', 'fractions_%d.docx' % n)
    word('<w:p><m:oMath>' + nest('<m:rad><m:radPr><m:degHide m:val="1"/></m:radPr><m:deg/><m:e><m:r><m:t>1+</m:t></m:r>', '</m:e></m:rad>', n, '<m:r><m:t>x</m:t></m:r>') + '</m:oMath></w:p>', 'roots_%d.docx' % n)
    g = '<a:off x="0" y="0"/><a:ext cx="3000000" cy="3000000"/><a:chOff x="0" y="0"/><a:chExt cx="3000000" cy="3000000"/>'
    word('<w:p><w:r><w:drawing><wp:inline><wp:extent cx="3000000" cy="3000000"/><wp:docPr id="1" name="g"/><a:graphic><a:graphicData uri="http://schemas.microsoft.com/office/word/2010/wordprocessingGroup"><wpg:wgp><wpg:cNvGrpSpPr/><wpg:grpSpPr><a:xfrm>' + g + '</a:xfrm></wpg:grpSpPr>'
         + nest('<wpg:grpSp><wpg:cNvPr id="2" name="x"/><wpg:cNvGrpSpPr/><wpg:grpSpPr><a:xfrm rot="600000">' + g + '</a:xfrm></wpg:grpSpPr>', '</wpg:grpSp>', n, '<wps:wsp><wps:cNvPr id="3" name="s"/><wps:cNvSpPr/><wps:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="3000000" cy="3000000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:solidFill><a:srgbClr val="4472C4"/></a:solidFill></wps:spPr><wps:bodyPr/></wps:wsp>')
         + '</wpg:wgp></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>', 'groups_%d.docx' % n)
word(nest('<w:foo>', '</w:foo>', 200000, '<w:p>' + T + '</w:p>'), 'unknown_200000.docx')

PN = 'xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math" xmlns:a14="http://schemas.microsoft.com/office/drawing/2010/main" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"'
def slide(x, name): swap(src + '/pptx/01_placeholders.pptx', 'ppt/slides/slide1.xml', '<?xml version="1.0" encoding="UTF-8"?><p:sld %s><p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>%s</p:spTree></p:cSld></p:sld>' % (PN, x), name)
S = '<p:sp><p:nvSpPr><p:cNvPr id="3" name="s"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x="1000000" y="1000000"/><a:ext cx="3000000" cy="3000000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:solidFill><a:srgbClr val="4472C4"/></a:solidFill></p:spPr><p:txBody><a:bodyPr/><a:lstStyle/><a:p>%s</a:p></p:txBody></p:sp>'
g = '<a:off x="0" y="0"/><a:ext cx="9000000" cy="6000000"/><a:chOff x="0" y="0"/><a:chExt cx="9000000" cy="6000000"/>'
for n in (140, 20000):
    slide(nest('<p:grpSp><p:nvGrpSpPr><p:cNvPr id="2" name="g"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm rot="600000">' + g + '</a:xfrm><a:effectLst><a:outerShdw blurRad="50000" dist="30000"><a:srgbClr val="000000"/></a:outerShdw></a:effectLst></p:grpSpPr>' if n < 200 else '<p:grpSp><p:nvGrpSpPr/><p:grpSpPr/>', '</p:grpSp>', n, S % '<a:r><a:t>innermost</a:t></a:r>'), 'groups_%d.pptx' % n)
    slide('<mc:AlternateContent><mc:Choice Requires="a14">' + S % ('<a14:m><m:oMath>' + nest('<m:f><m:num><m:r><m:t>1</m:t></m:r></m:num><m:den>', '</m:den></m:f>', n // 2, '<m:r><m:t>x</m:t></m:r>') + '</m:oMath></a14:m>') + '</mc:Choice></mc:AlternateContent>', 'fractions_%d.pptx' % n)
    slide(nest('<mc:AlternateContent><mc:Choice Requires="a14">', '</mc:Choice></mc:AlternateContent>', n, S % '<a:r><a:t>innermost</a:t></a:r>'), 'choices_%d.pptx' % n)

def pdf(objs, name, tail=b''):
    b = bytearray(b'%PDF-1.7\n'); pos = {}
    for n, x in objs.items(): pos[n] = len(b); b += b'%d 0 obj\n' % n + x + b'\nendobj\n'
    x = len(b); m = max(objs) + 1; b += b'xref\n0 %d\n0000000000 65535 f \n' % m
    for i in range(1, m): b += b'%010d 00000 n \n' % pos[i] if i in pos else b'0000000000 65535 f \n'
    open(os.path.join(out, name), 'wb').write(bytes(b) + b'trailer\n<</Size %d/Root 1 0 R%s>>\nstartxref\n%d\n%%%%EOF\n' % (m, tail, x))
def st(d, x=b''): z = zlib.compress(d); return b'<<' + x + b'/Filter/FlateDecode/Length %d>>stream\n' % len(z) + z + b'\nendstream'
def base(content, res=b'', cat=b''): return {1: b'<</Type/Catalog/Pages 2 0 R%s>>' % cat, 2: b'<</Type/Pages/Kids[3 0 R]/Count 1>>', 3: b'<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 300]/Contents 4 0 R/Resources<<%s>>>>' % res, 4: content}
N = 100000
o = base(st(b'0 0 100 100 re f')); o[5] = b'[' * N + b']' * N; o[6] = b'<</A' * N + b' 1' + b'>>' * N; pdf(o, 'arrays.pdf', b'/Info 5 0 R')
pdf(base(st(b'[' * N + b'1 ' + b']' * N + b' TJ ' + b'q ' * N + b'/a <</B' * N + b' BDC ' + b'(' * N + b')' * N + b' Tj 1 0 0 rg 0 0 100 100 re f ' + b'Q ' * N)), 'content.pdf')
o = base(st(b'/F Do'), b'/XObject<</F 10 0 R>>'); K = 60     # forms in forms, as groups with soft masks
for i in range(K):
    k = 10 + i * 3; nx = k + 3 if i < K - 1 else None; r = b'/XObject<</F %d 0 R>>' % nx if nx else b''
    o[k] = st(b'/G gs 0.9 g 10 10 200 200 re f ' + (b'/F Do' if nx else b'1 0 0 rg 50 50 100 100 re f'), b'/Type/XObject/Subtype/Form/BBox[0 0 300 300]/Group<</S/Transparency/I true>>/Resources<<%s/ExtGState<</G<</SMask<</S/Luminosity/G %d 0 R>>/ca 0.9>>>>>>' % (r, k + 1))
    o[k + 1] = st(b'1 g 0 0 300 300 re f ' + (b'/F Do' if nx else b''), b'/Type/XObject/Subtype/Form/BBox[0 0 300 300]/Group<</S/Transparency/CS/DeviceGray>>/Resources<<%s>>' % r)
pdf(o, 'forms.pdf')
o = base(st(b'/Pattern cs /P scn 0 0 300 300 re f'), b'/Pattern<</P 10 0 R>>')     # patterns in patterns
for i in range(K):
    k = 10 + i; o[k] = st(b'/Pattern cs /P scn 0 0 90 90 re f 1 0 0 rg 5 5 9 9 re f' if i < K - 1 else b'0 0 1 rg 0 0 50 50 re f', b'/Type/Pattern/PatternType 1/PaintType 1/TilingType 1/BBox[0 0 100 100]/XStep 100/YStep 100/Resources<<%s>>' % (b'/Pattern<</P %d 0 R>>' % (k + 1) if i < K - 1 else b''))
pdf(o, 'patterns.pdf')
o = base(st(b'0 0 100 100 re f'), cat=b'/Outlines 10 0 R'); K = 3000; o[10] = b'<</First 11 0 R/Last 11 0 R/Count 1>>'      # headings in headings, pages in pages
for i in range(K): o[11 + i] = b'<</Title(Level %d)/Parent %d 0 R%s/Count 1>>' % (i, 10 + i, b'/First %d 0 R/Last %d 0 R' % (12 + i, 12 + i) if i < K - 1 else b'')
o[2] = b'<</Type/Pages/Kids[%d 0 R 3 0 R]/Count 2>>' % (11 + K)
for i in range(K): o[11 + K + i] = b'<</Type/Pages/Kids[%d 0 R]/Count 1>>' % (12 + K + i)
o[11 + 2 * K] = b'<</Type/Page/MediaBox[0 0 200 200]>>'
pdf(o, 'trees.pdf')
o = base(st(b'/S sh'), b'/Shading<</S<</ShadingType 1/ColorSpace/DeviceGray/Domain[0 1 0 1]/Matrix[300 0 0 300 0 0]/Function 5 0 R>>>>'); o[5] = st(b'{ ' * N + b'pop' + b' }' * N, b'/FunctionType 4/Domain[0 1 0 1]/Range[0 1]')
pdf(o, 'braces.pdf')
print(len(os.listdir(out)), 'files')
