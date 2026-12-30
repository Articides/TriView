"""Small JBIG2 (ITU-T T.88) encoder that produces test images for the decoder."""
import struct, numpy as np
QE = [(0x5601,1,1,1),(0x3401,2,6,0),(0x1801,3,9,0),(0x0AC1,4,12,0),(0x0521,5,29,0),(0x0221,38,33,0),(0x5601,7,6,1),(0x5401,8,14,0),(0x4801,9,14,0),(0x3801,10,14,0),(0x3001,11,17,0),(0x2401,12,18,0),(0x1C01,13,20,0),(0x1601,29,21,0),
 (0x5601,15,14,1),(0x5401,16,14,0),(0x5101,17,15,0),(0x4801,18,16,0),(0x3801,19,17,0),(0x3401,20,18,0),(0x3001,21,19,0),(0x2801,22,19,0),(0x2401,23,20,0),(0x2201,24,21,0),(0x1C01,25,22,0),(0x1801,26,23,0),(0x1601,27,24,0),(0x1401,28,25,0),(0x1201,29,26,0),(0x1101,30,27,0),(0x0AC1,31,28,0),
 (0x09C1,32,29,0),(0x08A1,33,30,0),(0x0521,34,31,0),(0x0441,35,32,0),(0x02A1,36,33,0),(0x0221,37,34,0),(0x0141,38,35,0),(0x0111,39,36,0),(0x0085,40,37,0),(0x0049,41,38,0),(0x0025,42,39,0),(0x0015,43,40,0),(0x0009,44,41,0),(0x0005,45,42,0),(0x0001,45,43,0),(0x5601,46,46,0)]
class Mq:
    def __init__(s): s.a = 0x8000; s.c = 0; s.ct = 12; s.out = bytearray([0])
    def bit(s, cx, k, d):
        i, mps = cx.get(k, (0, 0)); q, nm, nl, sw = QE[i]; s.a -= q
        if d == mps:
            if s.a & 0x8000: s.c += q; return
            if s.a < q: s.a = q
            else: s.c += q
            i = nm
        else:
            if s.a < q: s.c += q
            else: s.a = q
            if sw: mps ^= 1
            i = nl
        cx[k] = (i, mps)
        while True:
            s.a <<= 1; s.c <<= 1; s.ct -= 1
            if s.ct == 0: s.byteout()
            if s.a & 0x8000: break
    def byteout(s):
        if s.out[-1] == 0xFF: s.out.append(s.c >> 20 & 0xFF); s.c &= 0xFFFFF; s.ct = 7; return
        if s.c >= 0x8000000:
            s.out[-1] += 1
            if s.out[-1] == 0xFF: s.c &= 0x7FFFFFF; s.out.append(s.c >> 20 & 0xFF); s.c &= 0xFFFFF; s.ct = 7; return
        s.out.append(s.c >> 19 & 0xFF); s.c &= 0x7FFFF; s.ct = 8
    def flush(s):
        t = s.c + s.a; s.c |= 0xFFFF
        if s.c >= t: s.c -= 0x8000
        s.c <<= s.ct; s.byteout(); s.c <<= s.ct; s.byteout()
        if s.out[-1] != 0xFF: s.out.append(0xFF)
        s.out.append(0xAC); return bytes(s.out[1:])
    def integer(s, cx, v):
        """Annex A.2; v None means OOB."""
        prev = 1
        def put(b):
            nonlocal prev; s.bit(cx, prev, b); prev = (prev << 1 | b) if prev < 256 else ((prev << 1 | b) & 511) | 256
        if v is None: put(1); put(0); put(0); put(0); return
        put(1 if v < 0 else 0); n = abs(v)
        for i, (lo, bits) in enumerate([(0, 2), (4, 4), (20, 6), (84, 8), (340, 12), (4436, 32)]):
            if i == 5 or n < lo + (1 << bits):
                for _ in range(i): put(1)
                if i < 5: put(0)
                for b in range(bits - 1, -1, -1): put((n - lo) >> b & 1)
                return
    def iaid(s, cx, v, length):
        prev = 1
        for b in range(length - 1, -1, -1): d = v >> b & 1; s.bit(cx, prev, d); prev = prev << 1 | d
TPL = {0: [(-1,-2),(0,-2),(1,-2),(-2,-1),(-1,-1),(0,-1),(1,-1),(2,-1),(-4,0),(-3,0),(-2,0),(-1,0)], 1: [(-1,-2),(0,-2),(1,-2),(2,-2),(-2,-1),(-1,-1),(0,-1),(1,-1),(2,-1),(-3,0),(-2,0),(-1,0)], 2: [(-1,-2),(0,-2),(1,-2),(-2,-1),(-1,-1),(0,-1),(1,-1),(-2,0),(-1,0)], 3: [(-3,-1),(-2,-1),(-1,-1),(0,-1),(1,-1),(-4,0),(-3,0),(-2,0),(-1,0)]}
AT = {0: [(3,-1),(-3,-1),(2,-2),(-2,-2)], 1: [(3,-1)], 2: [(2,-1)], 3: [(2,-1)]}
# context layouts as (dx, dy) or AT index, most significant bit first (figures 3 to 6)
CTX = {0: ['A3',(-1,-2),(0,-2),(1,-2),'A2','A1',(-2,-1),(-1,-1),(0,-1),(1,-1),(2,-1),'A0',(-4,0),(-3,0),(-2,0),(-1,0)], 1: [(-1,-2),(0,-2),(1,-2),(2,-2),(-2,-1),(-1,-1),(0,-1),(1,-1),(2,-1),'A0',(-3,0),(-2,0),(-1,0)], 2: [(-1,-2),(0,-2),(1,-2),(-2,-1),(-1,-1),(0,-1),(1,-1),'A0',(-2,0),(-1,0)], 3: [(-3,-1),(-2,-1),(-1,-1),(0,-1),(1,-1),'A0',(-4,0),(-3,0),(-2,0),(-1,0)]}
SLTP = {0: 0x9B25, 1: 0x0795, 2: 0x00E5, 3: 0x0195}
def generic(mq, cx, im, tpl=0, tpgd=False, at=None, skip=None):
    h, w = im.shape; at = at or AT[tpl]; pos = [at[int(p[1])] if isinstance(p, str) else p for p in CTX[tpl]]; P = 40; g = np.zeros((h + P, w + 2 * P + 128), int); g[P:, P:P + w] = im; ltp = 0; g = g.tolist()
    for y in range(h):
        if tpgd:
            same = g[y + P] == g[y + P - 1]; t = 1 if same else 0; mq.bit(cx, SLTP[tpl], t ^ ltp); ltp = t
            if same: continue
        rows = [(g[y + P + dy], P + dx) for dx, dy in pos]; cur = g[y + P]
        for x in range(w):
            if skip is not None and skip[y][x]: continue
            k = 0
            for r, d in rows: k = k << 1 | r[x + d]
            mq.bit(cx, k, cur[x + P])
RCTX = {0: ([(-1,-1),(0,-1),(1,-1),(-1,0)], [(-1,-1),(0,-1),(1,-1),(-1,0),(0,0),(1,0),(-1,1),(0,1),(1,1)])}
def refine(mq, cx, im, ref, dx, dy, tpl=0, tpgr=False, at=((-1,-1),(-1,-1))):
    """Refinement coding (6.3) with the context layouts of figures 12 and 13."""
    h, w = im.shape; P = 8; g = np.zeros((h + 2 * P, w + 2 * P), int); g[P:P + h, P:P + w] = im; R = np.zeros((h + 2 * P + 80, w + 2 * P + 80), int)
    for y in range(ref.shape[0]):
        for x in range(ref.shape[1]):
            yy, xx = y + dy + P, x + dx + P
            if 0 <= yy < R.shape[0] and 0 <= xx < R.shape[1]: R[yy, xx] = ref[y, x]
    ltp = 0
    for y in range(h):
        if tpgr:
            typical = all((lambda n: n.min() != n.max() or im[y, x] == n[0, 0])(R[y + P - 1:y + P + 2, x + P - 1:x + P + 2]) for x in range(w)); t = int(typical); mq.bit(cx, 0x100 if tpl == 0 else 0x080, t ^ ltp); ltp = t
        for x in range(w):
            if tpgr and ltp:
                n = R[y + P - 1:y + P + 2, x + P - 1:x + P + 2]
                if n.min() == n.max(): continue
            G = lambda a, b: int(g[y + P + b, x + P + a]); F = lambda a, b: int(R[y + P + b, x + P + a])
            if tpl == 0: bits = [G(-1, 0), G(1, -1), G(0, -1), G(*at[0]), F(1, 1), F(0, 1), F(-1, 1), F(1, 0), F(0, 0), F(-1, 0), F(1, -1), F(0, -1), F(*at[1])]
            else: bits = [G(-1, 0), G(1, -1), G(0, -1), G(-1, -1), F(1, 1), F(0, 1), F(1, 0), F(0, 0), F(-1, 0), F(0, -1)]
            k = 0
            for i, b in enumerate(bits): k |= b << i
            mq.bit(cx, k, int(im[y, x]))
def seg(num, typ, data, refs=(), page=1, length=None): return struct.pack('>IBB', num, typ, len(refs) << 5) + bytes(refs) + struct.pack('>BI', page, len(data) if length is None else length) + data
def page_info(w, h, black=False, stripe=0): return struct.pack('>IIIIBH', w, h, 0, 0, 4 if black else 0, stripe)
def region(w, h, x, y, op=0): return struct.pack('>IIIIB', w, h, x, y, op)
def ats(l): return b''.join(struct.pack('bb', *a) for a in l)
def generic_seg(im, tpl=0, tpgd=False, at=None, x=0, y=0, op=0):
    mq = Mq(); generic(mq, {}, im, tpl, tpgd, at); return region(im.shape[1], im.shape[0], x, y, op) + bytes([tpl << 1 | (8 if tpgd else 0)]) + ats(at or AT[tpl]) + mq.flush()
def symbol_dict(syms, tpl=0, refs=None, rtpl=0):
    """syms: glyph bitmaps sorted into height classes. refs: optional {index: (reference index, dx, dy)} for refined symbols."""
    mq = Mq(); cx = {}; I = {k: {} for k in ('DH', 'DW', 'EX', 'AI', 'ID', 'RDX', 'RDY')}; rcx = {}; order = sorted(range(len(syms)), key=lambda i: (syms[i].shape[0], syms[i].shape[1])); hc = 0; k = 0; ids = []; n = len(syms); clen = max(1 if False else 0, (n - 1).bit_length())
    while k < n:
        h = syms[order[k]].shape[0]; mq.integer(I['DH'], h - hc); hc = h; w = 0
        while k < n and syms[order[k]].shape[0] == h:
            s = syms[order[k]]; mq.integer(I['DW'], s.shape[1] - w); w = s.shape[1]
            if refs is None: generic(mq, cx, s, tpl)
            else: # refinement/aggregate coding with one instance
                mq.integer(I['AI'], 1); r = refs.get(order[k])
                if r is None: r = (0, 0, 0)
                mq.iaid(I['ID'], r[0], clen); mq.integer(I['RDX'], r[1]); mq.integer(I['RDY'], r[2]); refine(mq, rcx, s, ids[r[0]] if r[0] < len(ids) else None, r[1], r[2], rtpl)
            ids.append(s); k += 1
        mq.integer(I['DW'], None)
    mq.integer(I['EX'], 0); mq.integer(I['EX'], n)
    flags = (2 if refs is not None else 0) | tpl << 10 | rtpl << 12
    return struct.pack('>H', flags) + ats(AT[tpl]) + (ats([(-1, -1), (-1, -1)]) if refs is not None and rtpl == 0 else b'') + struct.pack('>II', n, n) + mq.flush(), order
def text_region(w, h, inst, syms, order, x=0, y=0, strips=1, corner=1, transposed=False, op=0, dsoff=0, refined=None, rtpl=0):
    """inst: list of (x, y, symbol index) with (x, y) the reference corner. refined: {instance number: (bitmap, dx, dy)}"""
    mq = Mq(); I = {k: {} for k in ('DT', 'FS', 'DS', 'IT', 'ID', 'RI', 'RDW', 'RDH', 'RDX', 'RDY')}; rcx = {}; pos = {s: i for i, s in enumerate(order)}; clen = (len(order) - 1).bit_length(); ls = {1: 0, 2: 1, 4: 2, 8: 3}[strips]
    tt = (lambda q: q[0]) if transposed else (lambda q: q[1]); ss = (lambda q: q[1]) if transposed else (lambda q: q[0])
    L = sorted(enumerate(inst), key=lambda q: (tt(q[1]) // strips, ss(q[1]))); mq.integer(I['DT'], 0); stript = 0; firsts = 0; i = 0
    while i < len(L):
        t = tt(L[i][1]) // strips; mq.integer(I['DT'], t - stript); stript = t; first = True; cur = 0
        while i < len(L) and tt(L[i][1]) // strips == t:
            n, q = L[i]; s = ss(q)
            b = syms[q[2]]; ref = refined.get(n) if refined else None; bb = ref[0] if ref else b; ww, hh = bb.shape[1], bb.shape[0]
            # position of the leading edge along the strip
            if not transposed and corner > 1: s0 = s - (ww - 1)
            elif transposed and corner in (0, 2): s0 = s - (hh - 1)
            else: s0 = s
            if first: mq.integer(I['FS'], s0 - firsts); firsts = s0; first = False
            else: mq.integer(I['DS'], s0 - cur - dsoff)
            if strips > 1: mq.integer(I['IT'], tt(q) % strips)
            mq.iaid(I['ID'], pos[q[2]], clen)
            if refined is not None:
                mq.integer(I['RI'], 1 if ref else 0)
                if ref:
                    dw, dh = ww - b.shape[1], hh - b.shape[0]; mq.integer(I['RDW'], dw); mq.integer(I['RDH'], dh); mq.integer(I['RDX'], ref[1]); mq.integer(I['RDY'], ref[2]); refine(mq, rcx, bb, b, (dw >> 1) + ref[1], (dh >> 1) + ref[2], rtpl)
            cur = s0 + (hh if transposed else ww) - 1; i += 1
        mq.integer(I['DS'], None)
    fl = (2 if refined is not None else 0) | ls << 2 | corner << 4 | (64 if transposed else 0) | op << 7 | (dsoff & 31) << 10 | rtpl << 15
    return region(w, h, x, y) + struct.pack('>H', fl) + (ats([(-1, -1), (-1, -1)]) if refined is not None and rtpl == 0 else b'') + struct.pack('>I', len(inst)) + mq.flush()
def pattern_dict(pats, tpl=0):
    h, w = pats[0].shape; mq = Mq(); at = [(-w, 0), (-3, -1), (2, -2), (-2, -2)][:4 if tpl == 0 else 1]; generic(mq, {}, np.concatenate(pats, 1), tpl, at=at); return struct.pack('>BBBI', tpl << 1, w, h, len(pats) - 1) + mq.flush()
def halftone(w, h, gray, npat, pw, ph, tpl=0, x=0, y=0, rx=None, ry=0, gx=0, gy=0):
    H, W = gray.shape; bpp = max(1, (npat - 1).bit_length()); mq = Mq(); cx = {}; at = [(3 if tpl <= 1 else 2, -1), (-3, -1), (2, -2), (-2, -2)][:4 if tpl == 0 else 1]; code = gray ^ (gray >> 1)
    for j in range(bpp - 1, -1, -1): generic(mq, cx, (code >> j) & 1, tpl, at=at)
    return region(w, h, x, y) + bytes([tpl << 1]) + struct.pack('>IIiiHH', W, H, gx * 256, gy * 256, pw * 256 if rx is None else rx, ry) + mq.flush()
