"""Generates PDF test files into the folder given on the command line."""
import sys, os, io, math, zlib, random
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pdfwriter import *
import numpy as np
from PIL import Image, ImageDraw, ImageFont
out = sys.argv[1]; os.makedirs(out, exist_ok=True)
def P(n): return os.path.join(out, n + '.pdf')

# ---------------------------------------------------------------- standard fonts and encodings
p = Pdf(); p.info = {'Title': 'Fonts – Schriften', 'Author': 'TriView tests'}
std = ['Helvetica', 'Helvetica-Bold', 'Helvetica-Oblique', 'Helvetica-BoldOblique', 'Times-Roman', 'Times-Bold', 'Times-Italic', 'Times-BoldItalic', 'Courier', 'Courier-Bold', 'Courier-Oblique', 'Courier-BoldOblique']
f = {'F%d' % i: p.font(n) for i, n in enumerate(std)}; c = 'BT\n'
for i, n in enumerate(std): c += '/F%d 13 Tf 1 0 0 1 20 %d Tm (%s: Hamburgefonstiv \\344\\366\\374\\337 \\200 \\223q\\224 \\226 fi 123) Tj\n' % (i, 275 - i * 17, n)
f['S'] = p.font('Symbol', None); f['Z'] = p.font('ZapfDingbats', None)
c += '/S 14 Tf 1 0 0 1 20 60 Tm (abgdepSWX\\245\\261\\263\\322\\345) Tj /Z 14 Tf 1 0 0 1 20 36 Tm (!"4568ABHlnu\\244\\250\\300\\324) Tj ET'
p.page(c, {'Font': f})
d = {'A': p.font('Arial,BoldItalic'), 'B': p.font('TimesNewRomanPS-BoldMT'), 'C': p.font('Verdana', FirstChar=65, LastChar=70, Widths=[900] * 6), 'D': p.font('UnknownFont-Light', FontDescriptor={'Type': Name('FontDescriptor'), 'Flags': 34, 'FontName': Name('UnknownFont-Light'), 'ItalicAngle': 0, 'Ascent': 700, 'Descent': -200, 'StemV': 60}),
     'E': p.font('Helvetica', None, Encoding={'Type': Name('Encoding'), 'BaseEncoding': Name('MacRomanEncoding'), 'Differences': [65, Name('Aacute'), Name('Euro'), Name('Lslash'), Name('fi'), Name('uni0416')]}), 'F': p.font('Calibri')}
c = 'BT /A 16 Tf 20 260 Td (Arial,BoldItalic name) Tj /B 16 Tf 0 -24 Td (TimesNewRomanPS-BoldMT) Tj /C 16 Tf 0 -24 Td (ABCDEF) Tj /D 16 Tf 0 -24 Td (Unknown serif font) Tj /E 16 Tf 0 -24 Td (ABCDE mac: \\200\\205\\212 end) Tj /F 16 Tf 0 -24 Td (Calibri not embedded) Tj ET\n'
c += 'BT /A 12 Tf 1 0 0 1 20 100 Tm 5 Tc (spaced) Tj 0 Tc 20 Tw ( word space here) Tj 0 Tw 150 Tz ( wide) Tj 60 Tz ( narrow) Tj 100 Tz 5 Ts (up) Tj -5 Ts (down) Tj 0 Ts ET\n'
c += 'BT /A 30 Tf 1 0 0 1 20 60 Tm 1 Tr 1 0 0 RG (Outline) Tj 2 Tr 0.8 0.9 1 rg 0.5 w ( Both) Tj 0 Tr ET\nq BT /A 40 Tf 1 0 0 1 20 15 Tm 7 Tr (CLIPPED) Tj ET 0 1 0 rg 0 0 400 30 re f 0 0 1 rg 0 30 400 40 re f Q\n'
c += 'BT /A 14 Tf 0.866 0.5 -0.5 0.866 300 180 Tm 0 g (Rotated 30) Tj 0 1 -1 0 380 40 Tm (Vertical up) Tj 1 0 0 1 250 100 Tm [(K)120(ern)-600(ed)] TJ ET'
p.page(c, {'Font': d})
p.save(P('fonts'))

# ---------------------------------------------------------------- embedded fonts in all wrappers
F = sys.argv[2] if len(sys.argv) > 2 else None
if F:
    from fontTools.ttLib import TTFont
    from fontTools import subset
    p = Pdf(); rd = lambda n: open(os.path.join(F, n), 'rb').read(); fonts = {}
    clear, enc, tail = map(int, open(os.path.join(F, 'lens.txt')).read().split())
    cw = TTFont(os.path.join(F, 'test.otf')); cm = cw.getBestCmap(); W = [cw['hmtx'][cm[c]][0] if c in cm else 0 for c in range(32, 127)]
    def desc(key, data, dd=None, flags=32): return {'Type': Name('FontDescriptor'), 'FontName': Name('AAAAAA+Test'), 'Flags': flags, 'FontBBox': [-200, -300, 1200, 1000], 'ItalicAngle': 0, 'Ascent': 900, 'Descent': -210, 'CapHeight': 660, 'StemV': 80, key: p.stream(data, dd)}
    fonts['T1'] = p.add({'Type': Name('Font'), 'Subtype': Name('Type1'), 'BaseFont': Name('AAAAAA+Test'), 'FirstChar': 32, 'LastChar': 126, 'Widths': W, 'Encoding': {'Type': Name('Encoding'), 'Differences': [35, Name('eacute'), Name('Aring')]}, 'FontDescriptor': desc('FontFile', rd('test.pfa.bin'), {'Length1': clear, 'Length2': enc, 'Length3': tail})})
    fonts['T1C'] = p.add({'Type': Name('Font'), 'Subtype': Name('Type1'), 'BaseFont': Name('AAAAAA+Test'), 'FirstChar': 32, 'LastChar': 126, 'Widths': W, 'Encoding': Name('WinAnsiEncoding'), 'FontDescriptor': desc('FontFile3', rd('test.cff'), {'Subtype': Name('Type1C')})})
    fonts['OTF'] = p.add({'Type': Name('Font'), 'Subtype': Name('Type1'), 'BaseFont': Name('AAAAAA+Test'), 'FirstChar': 32, 'LastChar': 126, 'Widths': W, 'Encoding': Name('WinAnsiEncoding'), 'FontDescriptor': desc('FontFile3', rd('test.otf'), {'Subtype': Name('OpenType')})})
    order = cw.getGlyphOrder(); gid = {n: i for i, n in enumerate(order)}; dw = [cw['hmtx'][n][0] for n in order]
    fonts['CID'] = p.add({'Type': Name('Font'), 'Subtype': Name('Type0'), 'BaseFont': Name('AAAAAA+Test'), 'Encoding': Name('Identity-H'), 'DescendantFonts': [p.add({'Type': Name('Font'), 'Subtype': Name('CIDFontType0'), 'BaseFont': Name('AAAAAA+Test'), 'CIDSystemInfo': {'Registry': 'Adobe', 'Ordering': 'Identity', 'Supplement': 0}, 'DW': 1000, 'W': [0, dw], 'FontDescriptor': desc('FontFile3', rd('testcid.cff'), {'Subtype': Name('CIDFontType0C')}, 4)})]})
    # TrueType subsets of real fonts, simple and composite
    def tt(path, text, num=0):
        o = subset.Options(); o.notdef_outline = True; o.glyph_names = True; o.drop_tables += ['GSUB', 'GPOS', 'GDEF', 'DSIG', 'MATH']; fo = TTFont(path, fontNumber=num); s = subset.Subsetter(o); s.populate(text=text); s.subset(fo); fo.flavor = None; b = io.BytesIO(); fo.save(b); return b.getvalue(), TTFont(io.BytesIO(b.getvalue()))
    data, fo = tt('C:/Windows/Fonts/georgia.ttf', 'The quick brown fox 123éÅ'); u = fo['head'].unitsPerEm; cmap = fo.getBestCmap(); w1 = [round(fo['hmtx'][cmap[c]][0] * 1000 / u) if c in cmap else 0 for c in range(32, 256)]
    fonts['TT'] = p.add({'Type': Name('Font'), 'Subtype': Name('TrueType'), 'BaseFont': Name('AAAAAB+Georgia'), 'FirstChar': 32, 'LastChar': 255, 'Widths': w1, 'Encoding': Name('WinAnsiEncoding'), 'FontDescriptor': desc('FontFile2', data)})
    # symbolic subset with a (3,0) cmap only
    from fontTools.ttLib.tables._c_m_a_p import CmapSubtable
    t30 = CmapSubtable.newSubtable(4); t30.platformID, t30.platEncID, t30.language = 3, 0, 0; t30.cmap = {0xF000 + c: g for c, g in cmap.items() if c < 256}; fo['cmap'].tables = [t30]; b = io.BytesIO(); fo.save(b)
    fonts['TTS'] = p.add({'Type': Name('Font'), 'Subtype': Name('TrueType'), 'BaseFont': Name('AAAAAC+Georgia'), 'FirstChar': 32, 'LastChar': 255, 'Widths': w1, 'FontDescriptor': desc('FontFile2', b.getvalue(), None, 4)})
    txt = 'Zażółć gęślą – Ελληνικά, Кириллица'; data, fo = tt('C:/Windows/Fonts/arial.ttf', txt); u = fo['head'].unitsPerEm; cmap = fo.getBestCmap(); go = fo.getGlyphOrder(); g2 = {n: i for i, n in enumerate(go)}
    tu = '/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /X def /CMapType 2 def 1 begincodespacerange <0000> <FFFF> endcodespacerange\n%d beginbfchar\n' % len(set(txt)) + ''.join('<%04X> <%s>\n' % (g2[cmap[ord(ch)]], ch.encode('utf-16-be').hex()) for ch in set(txt)) + 'endbfchar endcmap end end'
    fonts['C2'] = p.add({'Type': Name('Font'), 'Subtype': Name('Type0'), 'BaseFont': Name('AAAAAD+Arial'), 'Encoding': Name('Identity-H'), 'ToUnicode': p.stream(tu), 'DescendantFonts': [p.add({'Type': Name('Font'), 'Subtype': Name('CIDFontType2'), 'BaseFont': Name('AAAAAD+Arial'), 'CIDSystemInfo': {'Registry': 'Adobe', 'Ordering': 'Identity', 'Supplement': 0}, 'W': [0, [round(fo['hmtx'][n][0] * 1000 / u) for n in go]], 'CIDToGIDMap': Name('Identity'), 'FontDescriptor': desc('FontFile2', data, None, 4)})]})
    hexs = lambda s, m: ''.join('%04X' % m(ch) for ch in s)
    c = 'BT /T1 18 Tf 20 270 Td (Type 1 (eexec) #$ Quick) Tj /T1C 18 Tf 0 -30 Td (Type 1C \\(CFF\\) font \\351) Tj /OTF 18 Tf 0 -30 Td (OpenType CFF wrapped) Tj /CID 18 Tf 0 -30 Td <%s> Tj /TT 18 Tf 0 -30 Td (The quick brown fox 123\\351\\305) Tj /TTS 18 Tf 0 -30 Td (The quick brown fox 123) Tj /C2 18 Tf 0 -30 Td <%s> Tj ET' % (hexs('CID keyed CFF', lambda ch: gid[cm[ord(ch)]]), hexs(txt, lambda ch: g2[cmap[ord(ch)]]))
    p.page(c, {'Font': fonts})
    # East Asian text without embedded fonts, horizontal and vertical
    def cjk(base, enc, ordering, v=False):
        return p.add({'Type': Name('Font'), 'Subtype': Name('Type0'), 'BaseFont': Name(base), 'Encoding': Name(enc), 'DescendantFonts': [p.add({'Type': Name('Font'), 'Subtype': Name('CIDFontType0'), 'BaseFont': Name(base), 'CIDSystemInfo': {'Registry': 'Adobe', 'Ordering': ordering, 'Supplement': 2}, 'DW': 1000, 'W': [1, 95, 500, 231, 632, 500]})]})
    ff = {'J': cjk('HeiseiMin-W3', '90ms-RKSJ-H', 'Japan1'), 'JV': cjk('HeiseiKakuGo-W5', '90ms-RKSJ-V', 'Japan1'), 'G': cjk('STSong-Light', 'GBK-EUC-H', 'GB1'), 'K': cjk('HYSMyeongJo-Medium', 'KSCms-UHC-H', 'Korea1'), 'U': cjk('HeiseiMin-W3', 'UniJIS-UCS2-H', 'Japan1'), 'T': cjk('MSung-Light', 'ETen-B5-H', 'CNS1')}
    c = 'BT /J 20 Tf 20 260 Td <%s> Tj /G 20 Tf 0 -30 Td <%s> Tj /K 20 Tf 0 -30 Td <%s> Tj /U 20 Tf 0 -30 Td <%s> Tj /T 20 Tf 0 -30 Td <%s> Tj /JV 20 Tf 1 0 0 1 350 270 Tm <%s> Tj ET' % ('日本語のテキスト ABC'.encode('cp932').hex(), '简体中文字体 ABC'.encode('gbk').hex(), '한국어 텍스트 ABC'.encode('cp949').hex(), '日本語 Unicode かな'.encode('utf-16-be').hex(), '繁體中文字型'.encode('cp950').hex(), '縦書き（ー）、文字。'.encode('cp932').hex())
    p.page(c, {'Font': ff}); p.save(P('embedded'))

# ---------------------------------------------------------------- vector graphics
p = Pdf(); c = '1 0 0 RG 6 w 20 250 m 60 290 l 100 250 l S 1 j 1 J 120 250 m 160 290 l 200 250 l S 2 j 2 J 220 250 m 260 290 l 300 250 l S 0 j 0 J 1 w\n'
c += '[8 4] 0 d 20 230 m 380 230 l S [2 6] 3 d 1 J 3 w 20 220 m 380 220 l S [] 0 d 0 J 0 w 20 210 m 380 210 l S 0.3 w 20 205 m 380 206 l S\n'
c += '0 0.5 0 rg 60 150 m 100 200 l 140 150 l 40 180 l 160 180 l h f 200 0 0 rg 0 0 0.8 rg 220 150 m 260 200 l 300 150 l 200 180 l 320 180 l h f*\n'
c += '0.9 0.7 0 rg 0 G 2 w 20 80 60 50 re B 0.2 0.8 0.8 rg 100 80 m 100 130 160 130 160 80 c 150 60 110 60 100 80 c b q 200 60 80 80 re W n 0.5 g 200 60 m 280 140 l 280 60 l f 240 100 m 300 160 l 1 0 0 RG 10 w S Q\n'
c += 'q 1 0 0.5 1 0 0 cm 5 w 0 0 1 RG 270 70 60 50 re S Q q 3 0 0 1 0 0 cm 4 w 100 20 m 120 50 l S Q 0.2 g\n' + ''.join('%d 20 0.5 30 re f ' % (20 + i * 4) for i in range(20)) + ''.join('120 %g 100 0.3 re f ' % (20 + i * 3) for i in range(10))
p.page(c); p.page(c, Rotate=90); p.page(c, CropBox=[50, 50, 350, 280]); p.page(c, Rotate=270, UserUnit=1.5); p.page([c[:200], c[200:]], Rotate=180); p.save(P('vector'))

# ---------------------------------------------------------------- images
random.seed(1); rng = np.random.default_rng(3)
def pic(w, h):
    y, x = np.mgrid[0:h, 0:w]; a = np.stack([x * 255 // max(1, w - 1), y * 255 // max(1, h - 1), ((x // 8 + y // 8) % 2) * 200 + 30], 2).astype(np.uint8); im = Image.fromarray(a); dr = ImageDraw.Draw(im); dr.ellipse([w * .25, h * .25, w * .75, h * .75], fill=(250, 220, 40)); dr.text((w * .3, h * .4), 'Img', fill=(0, 0, 0), font=ImageFont.truetype('arial.ttf', h // 4)); return im
im = pic(96, 72); p = Pdf(); X = {}
def img(name, data, w=96, h=72, cs=Name('DeviceRGB'), bpc=8, **k):
    d = {'Type': Name('XObject'), 'Subtype': Name('Image'), 'Width': w, 'Height': h, 'BitsPerComponent': bpc}
    if cs is not None: d['ColorSpace'] = cs
    d.update(k); X[name] = p.stream(data, d); return X[name]
rgb = im.tobytes(); gray = im.convert('L'); cmyk = im.convert('CMYK'); jp = lambda i, **k: (lambda b: (i.save(b, 'JPEG', quality=92, **k), b.getvalue())[1])(io.BytesIO()); j2 = lambda i, **k: (lambda b: (i.save(b, 'JPEG2000', **k), b.getvalue())[1])(io.BytesIO())
img('rgb', rgb); img('gray', gray.tobytes(), cs=Name('DeviceGray')); img('cmyk', cmyk.tobytes(), cs=Name('DeviceCMYK')); img('jpg', jp(im), Filter=Name('DCTDecode')); img('jpgg', jp(gray), cs=Name('DeviceGray'), Filter=Name('DCTDecode'))
img('jpgk', jp(cmyk), cs=Name('DeviceCMYK'), Filter=Name('DCTDecode'), Decode=[1, 0] * 4); img('jpx', j2(im), Filter=Name('JPXDecode')); img('jpx2', j2(im, irreversible=True, quality_mode='rates', quality_layers=[8]), cs=None, Filter=Name('JPXDecode'))
q = im.quantize(16); pal = bytes(q.getpalette()[:48]); a = np.asarray(q); p4 = np.packbits(((a[:, :, None] >> np.array([3, 2, 1, 0])) & 1).reshape(72, -1).astype(np.uint8), axis=1).tobytes()
img('idx4', p4, cs=[Name('Indexed'), Name('DeviceRGB'), 15, Hex(pal)], bpc=4); img('idx8', a.astype(np.uint8).tobytes(), cs=[Name('Indexed'), Name('DeviceRGB'), 15, p.stream(pal)])
one = np.asarray(gray) > 128; img('bw', np.packbits(one, axis=1).tobytes(), cs=Name('DeviceGray'), bpc=1); img('bwinv', np.packbits(one, axis=1).tobytes(), cs=Name('DeviceGray'), bpc=1, Decode=[1, 0]); img('mask', np.packbits(one, axis=1).tobytes(), cs=None, bpc=1, ImageMask=True)
two = np.asarray(gray) >> 6; img('g2', np.packbits(((two[:, :, None] >> np.array([1, 0])) & 1).reshape(72, -1).astype(np.uint8), axis=1).tobytes(), cs=Name('DeviceGray'), bpc=2)
img('rgb16', (np.asarray(im).astype('>u2') * 257).tobytes(), bpc=16)
yy, xx = np.mgrid[0:72, 0:96]; soft = p.stream(np.clip((40 - np.hypot(xx - 48, yy - 36)) * 12, 0, 255).astype(np.uint8).tobytes(), {'Type': Name('XObject'), 'Subtype': Name('Image'), 'Width': 96, 'Height': 72, 'ColorSpace': Name('DeviceGray'), 'BitsPerComponent': 8})
img('smask', rgb, SMask=soft); small = p.stream(np.array([[255, 128, 0], [128, 255, 128], [0, 128, 255]], np.uint8).tobytes(), {'Type': Name('XObject'), 'Subtype': Name('Image'), 'Width': 3, 'Height': 3, 'ColorSpace': Name('DeviceGray'), 'BitsPerComponent': 8}); img('smask3', rgb, SMask=small)
img('exmask', rgb, Mask=p.stream(np.packbits(one, axis=1).tobytes(), {'Type': Name('XObject'), 'Subtype': Name('Image'), 'Width': 96, 'Height': 72, 'ImageMask': True, 'BitsPerComponent': 1})); img('key', a.astype(np.uint8).tobytes(), cs=[Name('Indexed'), Name('DeviceRGB'), 15, Hex(pal)], Mask=[int(a[36, 30]), int(a[36, 30])])
def pngpred(b, bpp, row):
    o = bytearray(); prev = bytes(row)
    for y in range(0, len(b), row):
        r = b[y:y + row]; t = (y // row) % 5; o.append(t)
        for i in range(row):
            A = r[i - bpp] if i >= bpp else 0; B = prev[i]; C = prev[i - bpp] if i >= bpp else 0; pa, pb, pc = abs(B - C), abs(A - C), abs(A + B - 2 * C)
            o.append((r[i] - (0, A, B, (A + B) // 2, A if pa <= pb and pa <= pc else B if pb <= pc else C)[t]) & 255)
        prev = r
    return bytes(o)
img('pred', zlib.compress(pngpred(rgb, 3, 288)), Filter=Name('FlateDecode'), DecodeParms={'Predictor': 15, 'Colors': 3, 'Columns': 96}); tp = np.asarray(im).astype(int); tp = np.concatenate([tp[:, :1], tp[:, 1:] - tp[:, :-1]], 1).astype(np.uint8)
import base64
img('tiffp', base64.a85encode(zlib.compress(tp.tobytes())) + b'~>', Filter=[Name('ASCII85Decode'), Name('FlateDecode')], DecodeParms=[None, {'Predictor': 2, 'Colors': 3, 'Columns': 96}]); img('hexrl', b''.join(bytes([len(rgb[i:i + 100]) - 1]) + rgb[i:i + 100] for i in range(0, len(rgb), 100)).hex().encode() + b'80>', Filter=[Name('ASCIIHexDecode'), Name('RunLengthDecode')])
def tif(i, comp): b = io.BytesIO(); i.save(b, 'TIFF', compression=comp, tiffinfo={278: i.size[1]}); t = Image.open(io.BytesIO(b.getvalue())); return b''.join(b.getvalue()[o:o + n] for o, n in zip(t.tag_v2[273], t.tag_v2[279])), t.tag_v2[262]
g4, ph = tif(Image.fromarray(one), 'group4'); img('fax', g4, cs=Name('DeviceGray'), bpc=1, Filter=Name('CCITTFaxDecode'), DecodeParms={'K': -1, 'Columns': 96, 'Rows': 72, 'BlackIs1': ph == 1 and False})
img('sep', gray.tobytes(), cs=[Name('Separation'), Name('Spot'), Name('DeviceCMYK'), p.add({'FunctionType': 2, 'Domain': [0, 1], 'C0': [0, 0, 0, 0], 'C1': [0, 1, 0.5, 0], 'N': 1})]); img('lab', np.stack([np.asarray(gray), xx * 255 // 95, yy * 255 // 71], 2).astype(np.uint8).tobytes(), cs=[Name('Lab'), {'WhitePoint': [0.9505, 1, 1.089], 'Range': [-100, 100, -100, 100]}])
icc = p.stream(b'\0' * 128, {'N': 3, 'Alternate': Name('DeviceRGB')}); img('icc', rgb, cs=[Name('ICCBased'), icc]); lz = None
names = list(X); cols = 7; c = '0.85 1 0.85 rg 0 0 760 480 re f 0.7 0.2 0.5 rg\n'
for i, n in enumerate(names): c += 'q 100 0 0 75 %d %d cm /%s Do Q BT 0 g /F 9 Tf %d %d Td (%s) Tj ET 0.7 0.2 0.5 rg\n' % (8 + (i % cols) * 107, 395 - (i // cols) * 95, n, 8 + (i % cols) * 107, 386 - (i // cols) * 95, n)
p.page(c, {'XObject': X, 'Font': {'F': p.font()}}, (760, 480))
inl = b'q 60 0 0 45 20 230 cm BI /W 12 /H 9 /CS /RGB /BPC 8 ID ' + im.resize((12, 9)).tobytes() + b' EI Q q 60 0 0 45 100 230 cm BI /W 96 /H 72 /CS /G /BPC 8 /F [/A85 /Fl] ID ' + base64.a85encode(zlib.compress(gray.tobytes())) + b'~> EI Q 0 0 1 rg q 60 0 0 45 180 230 cm BI /W 8 /H 8 /IM true /D [1 0] ID \x81\x42\x24\x18\x18\x24\x42\x81 EI Q\n'
inl += b'q 0.8 0.3 -0.3 0.8 60 30 cm 150 0 0 110 0 0 cm /rgb Do Q q 150 0 0 -110 230 160 cm /jpg Do Q q 100 0 40 80 250 170 cm /smask Do Q'
p.page(inl.decode('latin-1'), {'XObject': X}); p.save(P('images'))

# ---------------------------------------------------------------- colour, shadings, patterns
p = Pdf(); fn = lambda c0, c1, n=1: {'FunctionType': 2, 'Domain': [0, 1], 'C0': c0, 'C1': c1, 'N': n}; RGB = Name('DeviceRGB')
st = {'FunctionType': 3, 'Domain': [0, 1], 'Functions': [fn([1, 0, 0], [1, 1, 0]), fn([1, 1, 0], [0, 0.6, 0]), fn([0, 0.6, 0], [0, 0, 1])], 'Bounds': [0.3, 0.7], 'Encode': [0, 1, 0, 1, 0, 1]}
ps = p.stream('{ 2 copy mul 3 1 roll add 2 div dup 0.5 gt { pop 1 } { 2 mul } ifelse 0.3 exch }', {'FunctionType': 4, 'Domain': [0, 1, 0, 1], 'Range': [0, 1, 0, 1, 0, 1]})
smp = p.stream(bytes([255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0]), {'FunctionType': 0, 'Domain': [0, 1], 'Range': [0, 1, 0, 1, 0, 1], 'Size': [4], 'BitsPerSample': 8})
SH = {'ax': {'ShadingType': 2, 'ColorSpace': RGB, 'Coords': [0, 0, 100, 40], 'Function': st, 'Extend': [True, True]}, 'ax2': {'ShadingType': 2, 'ColorSpace': RGB, 'Coords': [20, 0, 80, 0], 'Function': smp, 'Extend': [False, False]},
      'rad': {'ShadingType': 3, 'ColorSpace': RGB, 'Coords': [50, 40, 5, 60, 40, 38], 'Function': st, 'Extend': [True, False]}, 'cone': {'ShadingType': 3, 'ColorSpace': RGB, 'Coords': [20, 40, 10, 75, 40, 25], 'Function': fn([1, 1, 1], [0.1, 0.1, 0.6]), 'Extend': [True, True]},
      'fun': {'ShadingType': 1, 'ColorSpace': RGB, 'Matrix': [100, 0, 0, 80, 0, 0], 'Function': ps}, 'cm': {'ShadingType': 2, 'ColorSpace': Name('DeviceCMYK'), 'Coords': [0, 0, 100, 0], 'Function': fn([1, 0, 0, 0], [0, 0, 1, 0.2]), 'Extend': [True, True]}}
def bits(*vals): 
    v = 0; n = 0
    for x, b in vals: v = (v << b) | (int(round(x)) & ((1 << b) - 1)); n += b
    return (v << (-n % 8)).to_bytes((n + 7) // 8, 'big')
def vtx(fl, x, y, col): return bits((fl, 8), (x / 100 * 65535, 16), (y / 80 * 65535, 16), *[(k * 255, 8) for k in col])
dec = [0, 100, 0, 80, 0, 1, 0, 1, 0, 1]; mesh = lambda t, d, **k: p.stream(d, dict({'ShadingType': t, 'ColorSpace': RGB, 'BitsPerCoordinate': 16, 'BitsPerComponent': 8, 'BitsPerFlag': 8, 'Decode': dec}, **k))
SH['tri'] = mesh(4, vtx(0, 10, 10, (1, 0, 0)) + vtx(0, 90, 10, (0, 1, 0)) + vtx(0, 50, 70, (0, 0, 1)) + vtx(1, 95, 75, (1, 1, 0)))
SH['lat'] = mesh(5, b''.join(bits((x / 100 * 65535, 16), (y / 80 * 65535, 16), *[(k * 255, 8) for k in col]) for x, y, col in [(5, 5, (1, 0, 0)), (50, 15, (0, 1, 0)), (95, 5, (0, 0, 1)), (5, 75, (0, 1, 1)), (50, 60, (1, 1, 1)), (95, 75, (1, 0, 1))]), VerticesPerRow=3)
def patch(fl, pts, cols): return bits((fl, 8), *[x for a, b in pts for x in ((a / 100 * 65535, 16), (b / 80 * 65535, 16))], *[(k * 255, 8) for c3 in cols for k in c3])
coons = [(10, 10), (0, 30), (20, 50), (10, 70), (25, 78), (35, 60), (50, 70), (60, 50), (40, 30), (50, 10), (35, 20), (25, 2)]
SH['coons'] = mesh(6, patch(0, coons, [(1, 0, 0), (1, 1, 0), (0, 1, 0), (0, 0, 1)]) + patch(2, [(65, 0), (80, 20), (95, 10), (85, 30), (99, 50), (90, 70), (80, 75), (65, 60)], [(1, 0, 1), (0, 1, 1)]))
SH['tens'] = mesh(7, patch(0, coons + [(30, 30), (20, 60), (45, 45), (40, 25)], [(1, 0, 0), (1, 1, 1), (0, 0.4, 0), (0, 0, 1)]))
c = ''
for i, n in enumerate(SH): c += 'q 1 0 0 1 %d %d cm 0 0 100 80 re W n /%s sh Q\n' % (10 + (i % 5) * 108, 100 + (1 - i // 5) * 95, n)
c += ''.join('%s k %d 10 24 24 re f ' % (k, 10 + i * 26) for i, k in enumerate(['0 0 0 0', '1 0 0 0', '0 1 0 0', '0 0 1 0', '1 1 0 0', '0 1 1 0', '1 0 1 0', '1 1 1 0', '0 0 0 1', '0 0 0 0.5', '0.5 0 0 0', '0 0.5 0 0', '0 0 0.5 0', '0.3 0.3 0.3 0.3', '1 0.5 0 0.2']))
p.page(c, {'Shading': SH}, (560, 300))
cell = p.stream('1 0 0 rg 0 0 5 5 re f 0 0 1 rg 5 5 5 5 re f', {'Type': Name('Pattern'), 'PatternType': 1, 'PaintType': 1, 'TilingType': 1, 'BBox': [0, 0, 10, 10], 'XStep': 10, 'YStep': 10, 'Resources': {}})
hat = p.stream('0.8 w 0 0 m 8 8 l S', {'Type': Name('Pattern'), 'PatternType': 1, 'PaintType': 2, 'TilingType': 1, 'BBox': [0, 0, 8, 8], 'XStep': 8, 'YStep': 8, 'Resources': {}}); rot = p.stream('0 0.5 0 rg 1 1 4 4 re f', {'Type': Name('Pattern'), 'PatternType': 1, 'PaintType': 1, 'TilingType': 1, 'BBox': [0, 0, 6, 6], 'XStep': 7, 'YStep': 7, 'Resources': {}, 'Matrix': [0.8, 0.6, -0.6, 0.8, 3, 2]})
big = p.stream('0.9 0.9 0.5 rg 0 0 90 60 re f 0.5 0 0.5 RG 3 w 10 10 70 40 re S', {'Type': Name('Pattern'), 'PatternType': 1, 'PaintType': 1, 'TilingType': 1, 'BBox': [0, 0, 90, 60], 'XStep': 100, 'YStep': 70, 'Resources': {}, 'Matrix': [1, 0, 0, 1, 20, 20]})
over = p.stream('0 0.4 0.8 rg 6 6 m 12 -4 l 18 6 l f', {'Type': Name('Pattern'), 'PatternType': 1, 'PaintType': 1, 'TilingType': 1, 'BBox': [0, -5, 20, 10], 'XStep': 12, 'YStep': 12, 'Resources': {}})
c = '/Pattern cs /cell scn 10 160 80 80 re f /hcs cs 0.8 0 0 /hat scn 100 160 80 80 re f 0 0.4 0 /hat scn 190 200 m 230 240 l 270 200 l 230 160 l f /Pattern cs /rot scn 280 160 80 80 re f /big scn 10 10 200 130 re f /sh scn 220 20 m 300 140 l 380 20 l f /Pattern CS /sh SCN 8 w 370 160 60 70 re S /over scn 390 20 60 110 re f'
p.page(c, {'Pattern': {'cell': cell, 'hat': hat, 'rot': rot, 'big': big, 'over': over, 'sh': {'PatternType': 2, 'Shading': dict(SH['ax'], Coords=[220, 20, 430, 140])}}, 'ColorSpace': {'hcs': [Name('Pattern'), RGB]}}, (460, 250)); p.save(P('shading'))

# ---------------------------------------------------------------- transparency
p = Pdf(); modes = ['Normal', 'Multiply', 'Screen', 'Overlay', 'Darken', 'Lighten', 'ColorDodge', 'ColorBurn', 'HardLight', 'SoftLight', 'Difference', 'Exclusion', 'Hue', 'Saturation', 'Color', 'Luminosity']
gs = {'B%d' % i: {'BM': Name(m)} for i, m in enumerate(modes)}; c = ''; ft = p.font()
for i, m in enumerate(modes):
    x, y = 10 + (i % 6) * 90, 210 - (i // 6) * 95
    c += 'q 1 0 0 1 %d %d cm q 80 0 0 70 0 0 cm /im Do Q /B%d gs 0.9 0.4 0.1 rg 10 10 35 50 re f 0.2 0.5 0.7 rg 35 20 35 30 re f Q BT /F 8 Tf %d %d Td (%s) Tj ET\n' % (x, y, i, x, y + 73, m)
imx = p.stream(pic(80, 70).tobytes(), {'Type': Name('XObject'), 'Subtype': Name('Image'), 'Width': 80, 'Height': 70, 'ColorSpace': RGB, 'BitsPerComponent': 8})
p.page(c, {'ExtGState': gs, 'XObject': {'im': imx}, 'Font': {'F': ft}}, (560, 300))
form = lambda c, res=None, **g: p.stream(c, dict({'Type': Name('XObject'), 'Subtype': Name('Form'), 'BBox': [0, 0, 100, 100], 'Resources': res or {}}, **({'Group': dict({'S': Name('Transparency'), 'CS': RGB}, **g)} if g is not None else {})))
two_ = '1 0 0 rg 10 10 50 50 re f 0 0 1 rg 35 35 50 50 re f'; mg = p.stream('0.2 g 0 0 100 100 re f 1 g 50 50 m 90 50 l 50 90 l f /s sh', {'Type': Name('XObject'), 'Subtype': Name('Form'), 'BBox': [0, 0, 100, 100], 'Resources': {'Shading': {'s': {'ShadingType': 2, 'ColorSpace': Name('DeviceGray'), 'Coords': [0, 0, 100, 0], 'Function': {'FunctionType': 2, 'Domain': [0, 1], 'C0': [0], 'C1': [1], 'N': 1}}}}, 'Group': {'S': Name('Transparency'), 'CS': Name('DeviceGray')}})
am = p.stream('0 g 50 5 m 95 50 l 50 95 l 5 50 l f', {'Type': Name('XObject'), 'Subtype': Name('Form'), 'BBox': [0, 0, 100, 100], 'Group': {'S': Name('Transparency')}, 'Resources': {}})
E = {'half': {'ca': 0.5, 'CA': 0.5}, 'lum': {'SMask': {'S': Name('Luminosity'), 'G': mg}}, 'alp': {'SMask': {'S': Name('Alpha'), 'G': am}}, 'none': {'SMask': Name('None')}, 'mul': {'BM': Name('Multiply')}, 'inv': {'SMask': {'S': Name('Luminosity'), 'G': mg, 'TR': {'FunctionType': 2, 'Domain': [0, 1], 'C0': [1], 'C1': [0], 'N': 1}}}}
Xo = {'g': form(two_), 'n': p.stream(two_, {'Type': Name('XObject'), 'Subtype': Name('Form'), 'BBox': [0, 0, 100, 100], 'Resources': {}}), 'iso': form('/mul gs ' + two_, {'ExtGState': {'mul': E['mul']}}, I=True), 'niso': form('/mul gs ' + two_, {'ExtGState': {'mul': E['mul']}}, I=False), 'im': imx}
c = '0.8 1 0.8 rg 0 100 560 100 re f 0.9 0.9 1 rg 0 200 560 20 re f ' + ''.join('q 1 0 0 1 %d %d cm %s Q\n' % (x, y, s) for x, y, s in [(5, 150, '/half gs /g Do'), (105, 150, '/half gs /n Do'), (205, 150, '/iso Do'), (305, 150, '/niso Do'), (405, 150, '/half gs /iso Do'), (5, 20, '/lum gs 0.8 0 0 rg 0 0 100 100 re f /none gs 0 g 0 0 10 10 re f'), (115, 20, '/alp gs 0 0.4 0.8 rg 0 0 100 100 re f'), (225, 20, '/lum gs q 100 0 0 100 0 0 cm /im Do Q'), (335, 20, '/inv gs 0.8 0 0 rg 0 0 100 100 re f'), (445, 20, '/half gs 10 w 0 0 0 RG 0.9 0.8 0 rg 10 10 80 80 re B')])
p.page(c, {'ExtGState': E, 'XObject': Xo}, (560, 270)); p.save(P('transparency'))

# ---------------------------------------------------------------- navigation, annotations, forms, layers, structure variants
def nav(**save):
    p = Pdf(); ft = p.font(); H = {'Font': {'F': ft}}; p.info = {'Title': 'Navigation ünï 漢字'}
    layer, layer2 = p.add({'Type': Name('OCG'), 'Name': 'Hidden'}), p.add({'Type': Name('OCG'), 'Name': 'Shown'})
    p1 = p.page('BT /F 20 Tf 30 250 Td (Page one with links) Tj ET /OC /L1 BDC BT /F 20 Tf 30 200 Td (THIS LAYER IS HIDDEN) Tj ET EMC /OC /L2 BDC BT /F 20 Tf 30 170 Td (Visible layer) Tj ET EMC', dict(H, Properties={'L1': layer, 'L2': layer2}))
    p2 = p.page('BT /F 20 Tf 30 250 Td (Page two) Tj ET', H); p3 = p.page('BT /F 20 Tf 30 250 Td (Page three) Tj ET', H, (300, 400))
    ap = p.stream('0.9 0.95 1 rg 0 0 100 20 re f 0 0 0.6 RG 0.5 0.5 99 19 re S BT /F 12 Tf 0 g 4 5 Td (Field value) Tj ET', {'Type': Name('XObject'), 'Subtype': Name('Form'), 'BBox': [0, 0, 100, 20], 'Resources': H})
    on, off = [p.stream(c, {'Type': Name('XObject'), 'Subtype': Name('Form'), 'BBox': [0, 0, 10, 10], 'Resources': {}}) for c in ('0 0 10 10 re S 0 0 m 10 10 l 0 10 m 10 0 l S', '0 0 10 10 re S')]
    an = [{'Subtype': Name('Link'), 'Rect': [30, 245, 120, 270], 'Border': [0, 0, 0], 'Dest': [p2, Name('XYZ'), 0, 270, None]}, {'Subtype': Name('Link'), 'Rect': [130, 245, 230, 270], 'A': {'S': Name('URI'), 'URI': 'https://example.com/a?b=1'}}, {'Subtype': Name('Link'), 'Rect': [30, 165, 150, 190], 'A': {'S': Name('GoTo'), 'D': 'chapter3'}},
          {'Subtype': Name('Widget'), 'FT': Name('Tx'), 'T': 'a', 'V': 'Field value', 'Rect': [30, 120, 180, 145], 'AP': {'N': ap}}, {'Subtype': Name('Widget'), 'FT': Name('Btn'), 'T': 'b', 'V': Name('Yes'), 'AS': Name('Yes'), 'Rect': [200, 120, 220, 140], 'AP': {'N': {'Yes': on, 'Off': off}}}, {'Subtype': Name('Widget'), 'FT': Name('Btn'), 'T': 'c', 'AS': Name('Off'), 'Rect': [230, 120, 250, 140], 'AP': {'N': {'Yes': on, 'Off': off}}},
          {'Subtype': Name('Widget'), 'FT': Name('Tx'), 'T': 'd', 'V': 'No appearance', 'DA': '/F 11 Tf 0 0 1 rg', 'Rect': [30, 90, 180, 110]}, {'Subtype': Name('Highlight'), 'C': [1, 1, 0], 'Rect': [30, 165, 100, 190], 'QuadPoints': [30, 188, 100, 188, 30, 166, 100, 166]}, {'Subtype': Name('Square'), 'C': [1, 0, 0], 'IC': [1, 0.9, 0.9], 'Rect': [270, 90, 370, 150], 'BS': {'W': 3}}, {'Subtype': Name('Circle'), 'C': [0, 0.5, 0], 'Rect': [280, 30, 360, 80]}, {'Subtype': Name('Ink'), 'C': [0, 0, 1], 'Rect': [30, 20, 200, 80], 'InkList': [[30, 20, 60, 70, 100, 30, 150, 75, 200, 25]]}, {'Subtype': Name('Text'), 'Rect': [380, 280, 400, 300], 'F': 2, 'Contents': 'hidden'}]
    p.objs[p1.n]['Annots'] = [p.add(dict(x, Type=Name('Annot'))) for x in an]
    o, o1, o2, o3 = [p.add(None) for _ in range(4)]; p.set(o, {'Type': Name('Outlines'), 'First': o1, 'Last': o3, 'Count': 3}); p.set(o1, {'Title': 'Chapter 1', 'Parent': o, 'Next': o3, 'First': o2, 'Last': o2, 'Count': 1, 'Dest': [p1, Name('Fit')]}); p.set(o2, {'Title': 'Section 1.1 – ünïcödé 漢字', 'Parent': o1, 'Dest': [p2, Name('FitH'), 200]}); p.set(o3, {'Title': 'Chapter 3', 'Parent': o, 'Prev': o1, 'A': {'S': Name('GoTo'), 'D': 'chapter3'}})
    p.cat.update({'Outlines': o, 'Names': {'Dests': {'Kids': [p.add({'Limits': ['a', 'd'], 'Names': ['chapter3', {'D': [p3, Name('XYZ'), 10, 390, 0]}]})]}}, 'PageLabels': {'Nums': [0, {'S': Name('r')}, 1, {'S': Name('D'), 'P': 'A-', 'St': 5}]}, 'AcroForm': {'Fields': [], 'DR': H, 'DA': '/F 0 Tf 0 g'}, 'OCProperties': {'OCGs': [layer, layer2], 'D': {'ON': [layer2], 'OFF': [layer]}}})
    return p.save(**save)
nav(path=P('nav')); nav(path=P('nav_objstm'), objstm=True); nav(path=P('nav_xrefstm'), xrefstream=True)
for m in ('rc4-40', 'rc4-128', 'aes-128', 'aes-256-r5', 'aes-256-r6'): nav(path=P('enc_' + m), encrypt=m, owner='boss'); nav(path=P('encpw_' + m), encrypt=m, user='secrét' if m != 'aes-256-r6' else 'secret', owner='boss')
nav(path=P('enc_objstm'), encrypt='aes-256-r6', objstm=True)
# damaged files
b = nav(path=P('bad_xref'), break_xref=7); open(P('bad_noxref'), 'wb').write(b[:b.rindex(b'xref\n0 ')]); open(P('bad_trunc'), 'wb').write(b[:len(b) * 2 // 3]); open(P('bad_header'), 'wb').write(b'junk line before header\r\n' * 5 + nav(path=P('tmp'))); os.remove(P('tmp'))
import re
open(P('bad_length'), 'wb').write(re.sub(rb'/Length \d+', b'/Length 7', b)); b = nav(path=P('nav_objstm'), objstm=True); open(P('bad_objstm'), 'wb').write(b[:b.rindex(b'startxref')].replace(b'/Type /XRef', b'/Type /XReg') if False else b[:b.rindex(b'startxref')] + b'startxref\n99999\n%%EOF'); open(P('bad_cr'), 'wb').write(nav(path=P('nav')).replace(b' 00000 n \n', b' 00000 n\r\n'))
print(len(os.listdir(out)), 'files')
