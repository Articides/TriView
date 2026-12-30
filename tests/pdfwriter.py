"""Tiny PDF writer used to generate test files for features that normal tools rarely produce."""
import zlib, hashlib, os, struct

class Ref:
    def __init__(s, n): s.n = n
class Name(str): pass
class Raw(str): pass
class Hex(bytes): pass

def ser(o, enc=None):
    if isinstance(o, Ref): return b'%d 0 R' % o.n
    if isinstance(o, Raw): return o.encode('latin-1')
    if isinstance(o, Name): return b'/' + ''.join(c if 33 <= ord(c) < 127 and c not in '#()<>[]{}/%' else '#%02X' % ord(c) for c in o).encode()
    if isinstance(o, bool): return b'true' if o else b'false'
    if o is None: return b'null'
    if isinstance(o, int): return b'%d' % o
    if isinstance(o, float): return (b'%.5f' % o).rstrip(b'0').rstrip(b'.')
    if isinstance(o, str): o = o.encode('latin-1') if all(ord(c) < 256 for c in o) else b'\xfe\xff' + o.encode('utf-16-be')
    if isinstance(o, Hex): return b'<' + bytes(enc(o) if enc else o).hex().encode() + b'>'
    if isinstance(o, bytes):
        if enc: o = enc(o)
        return b'(' + o.replace(b'\\', b'\\\\').replace(b'(', b'\\(').replace(b')', b'\\)').replace(b'\r', b'\\r') + b')'
    if isinstance(o, dict): return b'<<' + b' '.join(ser(Name(k)) + b' ' + ser(v, enc) for k, v in o.items()) + b'>>'
    if isinstance(o, (list, tuple)): return b'[' + b' '.join(ser(v, enc) for v in o) + b']'
    raise TypeError(type(o))

def rc4(key, d):
    s = list(range(256)); j = 0
    for i in range(256): j = (j + s[i] + key[i % len(key)]) & 255; s[i], s[j] = s[j], s[i]
    o = bytearray(); i = j = 0
    for b in d: i = (i + 1) & 255; j = (j + s[i]) & 255; s[i], s[j] = s[j], s[i]; o.append(b ^ s[(s[i] + s[j]) & 255])
    return bytes(o)

import ctypes, sys, glob
_lib = ctypes.CDLL(next(iter(glob.glob(os.path.join(sys.base_prefix, 'DLLs', 'libcrypto*.dll'))), 'libcrypto-3.dll'))
for _n in ('EVP_CIPHER_CTX_new', 'EVP_aes_128_cbc', 'EVP_aes_256_cbc'): getattr(_lib, _n).restype = ctypes.c_void_p
def aes(key, iv, d):
    """AES-CBC encryption without padding, through the OpenSSL library that comes with Python."""
    ctx = ctypes.c_void_p(_lib.EVP_CIPHER_CTX_new()); alg = ctypes.c_void_p(_lib.EVP_aes_128_cbc() if len(key) == 16 else _lib.EVP_aes_256_cbc())
    o = ctypes.create_string_buffer(len(d) + 32); n = ctypes.c_int()
    ok = _lib.EVP_EncryptInit_ex(ctx, alg, None, key, iv) and _lib.EVP_CIPHER_CTX_set_padding(ctx, 0) and _lib.EVP_EncryptUpdate(ctx, o, ctypes.byref(n), d, len(d))
    _lib.EVP_CIPHER_CTX_free(ctx)
    if not ok or n.value != len(d): raise RuntimeError('AES failed')
    return o.raw[:len(d)]
def pad16(d): n = 16 - len(d) % 16; return d + bytes([n]) * n
PAD = bytes.fromhex('28BF4E5E4E758A4164004E56FFFA01082E2E00B6D0683E802F0CA9FE6453697A')

def hash6(pw, salt, extra, r):
    k = hashlib.sha256(pw + salt + extra).digest()
    if r < 6: return k
    i = 0
    while True:
        k1 = (pw + k + extra) * 64; e = aes(k[:16], k[16:32], k1)
        k = [hashlib.sha256, hashlib.sha384, hashlib.sha512][sum(e[:16]) % 3](e).digest()
        i += 1
        if i >= 64 and e[-1] <= i - 32: break
    return k[:32]

class Pdf:
    def __init__(s): s.objs = [None]; s.pages = []; s.info = {}; s.cat = {'Type': Name('Catalog')}; s.pagesref = s.add(None)
    def add(s, o): s.objs.append(o); return Ref(len(s.objs) - 1)
    def set(s, r, o): s.objs[r.n] = o
    def stream(s, data, d=None, flate=True):
        if isinstance(data, str): data = data.encode('latin-1')
        d = dict(d or {})
        if flate and 'Filter' not in d: data = zlib.compress(data); d['Filter'] = Name('FlateDecode')
        return s.add((d, data))
    def page(s, content, res=None, size=(400, 300), **k):
        c = [s.stream(x) for x in content] if isinstance(content, list) else s.stream(content)
        p = {'Type': Name('Page'), 'Parent': s.pagesref, 'MediaBox': [0, 0, size[0], size[1]], 'Resources': res or {}, 'Contents': c}; p.update(k)
        r = s.add(p); s.pages.append(r); return r
    def font(s, base='Helvetica', enc='WinAnsiEncoding', **k):
        d = {'Type': Name('Font'), 'Subtype': Name('Type1'), 'BaseFont': Name(base)}
        if enc: d['Encoding'] = Name(enc)
        d.update(k); return s.add(d)
    def finish(s):
        s.set(s.pagesref, {'Type': Name('Pages'), 'Kids': s.pages, 'Count': len(s.pages)}); s.cat['Pages'] = s.pagesref
        s.root = s.add(s.cat); s.inf = s.add(s.info) if s.info else None
    def encryption(s, mode, user, owner):
        s.id = hashlib.md5(b'triview').digest(); P = -44 & 0xffffffff; pb = struct.pack('<I', P)
        if mode in ('rc4-40', 'rc4-128', 'aes-128'):
            n = 5 if mode == 'rc4-40' else 16; r = 2 if n == 5 else 3 if mode == 'rc4-128' else 4
            up = (user.encode('cp1252') + PAD)[:32]; op = ((owner or user).encode('cp1252') + PAD)[:32]
            h = hashlib.md5(op).digest()
            if r >= 3:
                for _ in range(50): h = hashlib.md5(h[:n]).digest()
            O = rc4(h[:n], up)
            if r >= 3:
                for i in range(1, 20): O = rc4(bytes(b ^ i for b in h[:n]), O)
            k = hashlib.md5(up + O + pb + s.id).digest()
            if r >= 3:
                for _ in range(50): k = hashlib.md5(k[:n]).digest()
            k = k[:n]
            if r == 2: U = rc4(k, PAD)
            else:
                U = rc4(k, hashlib.md5(PAD + s.id).digest())
                for i in range(1, 20): U = rc4(bytes(b ^ i for b in k), U)
                U += bytes(16)
            e = {'Filter': Name('Standard'), 'V': {2: 1, 3: 2, 4: 4}[r], 'R': r, 'Length': n * 8, 'O': Hex(O), 'U': Hex(U), 'P': P - (1 << 32)}
            if r == 4: e.update({'CF': {'StdCF': {'CFM': Name('AESV2'), 'Length': 16, 'AuthEvent': Name('DocOpen')}}, 'StmF': Name('StdCF'), 'StrF': Name('StdCF')})
            def crypt(num):
                kk = hashlib.md5(k + struct.pack('<I', num)[:3] + b'\0\0' + (b'sAlT' if r == 4 else b'')).digest()[:min(16, n + 5)]
                if r == 4: return lambda d: (lambda iv: iv + aes(kk, iv, pad16(d)))(hashlib.md5(d + b'iv').digest())
                return lambda d: rc4(kk, d)
        else:
            r = 5 if mode == 'aes-256-r5' else 6; k = hashlib.sha256(b'file key').digest(); up = user.encode(); op = (owner or user).encode()
            vs, ks, ovs, oks = b'VALIDSAL', b'KEY_SALT', b'OVALSALT', b'OKEYSALT'
            U = hash6(up, vs, b'', r) + vs + ks; UE = aes(hash6(up, ks, b'', r), bytes(16), k); O = hash6(op, ovs, U, r) + ovs + oks; OE = aes(hash6(op, oks, U, r), bytes(16), k)
            perms = pb + b'\xff\xff\xff\xffTadb1234'
            e = {'Filter': Name('Standard'), 'V': 5, 'R': r, 'Length': 256, 'O': Hex(O), 'U': Hex(U), 'OE': Hex(OE), 'UE': Hex(UE), 'P': P - (1 << 32), 'Perms': Hex(aes(k, bytes(16), perms)),
                 'CF': {'StdCF': {'CFM': Name('AESV3'), 'Length': 32, 'AuthEvent': Name('DocOpen')}}, 'StmF': Name('StdCF'), 'StrF': Name('StdCF')}
            def crypt(num): return lambda d: (lambda iv: iv + aes(k, iv, pad16(d)))(hashlib.md5(d + b'iv').digest())
        return e, crypt
    def body(s, n, o, enc):
        if isinstance(o, tuple):
            d, data = o
            if enc: data = enc(data)
            d = dict(d); d['Length'] = len(data)
            return b'%d 0 obj\n' % n + ser(d, enc) + b'\nstream\n' + data + b'\nendstream\nendobj\n'
        return b'%d 0 obj\n' % n + ser(o, enc) + b'\nendobj\n'
    def save(s, path, encrypt=None, user='', owner='', xrefstream=False, objstm=False, header=b'%PDF-1.7\n%\xe2\xe3\xcf\xd3\n', break_xref=None):
        s.finish(); extra = {}; crypt = None
        if encrypt:
            e, crypt = s.encryption(encrypt, user, owner); extra['Encrypt'] = s.add(e); extra['ID'] = [Hex(s.id), Hex(s.id)]
        out = bytearray(header); off = {}; packed = {}
        n = len(s.objs)
        if objstm:
            names = [i for i in range(1, n) if not isinstance(s.objs[i], tuple) and not (encrypt and i == extra['Encrypt'].n)]
            for k in range(0, len(names), 50):
                part = names[k:k + 50]; heads = b''; bod = b''
                for i in part: heads += b'%d %d ' % (i, len(bod)); bod += ser(s.objs[i]) + b' '
                r = s.stream(heads + bod, {'Type': Name('ObjStm'), 'N': len(part), 'First': len(heads)})
                for j, i in enumerate(part): packed[i] = (r.n, j)
            n = len(s.objs); xrefstream = True
        for i in range(1, n):
            if i in packed: continue
            off[i] = len(out); out += s.body(i, s.objs[i], crypt(i) if crypt and i != extra['Encrypt'].n else None)
        start = len(out); tr = {'Size': n, 'Root': s.root}
        if s.inf: tr['Info'] = s.inf
        tr.update(extra)
        if xrefstream:
            off[n] = start; rows = b''
            for i in range(n + 1): rows += struct.pack('>BIH', 0, 0, 65535) if i == 0 else struct.pack('>BIH', 2, *packed[i]) if i in packed else struct.pack('>BIH', 1, off[i], 0)
            w = 7; pr = b''.join(b'\x02' + bytes((rows[j * w + x] - (rows[(j - 1) * w + x] if j else 0)) & 255 for x in range(w)) for j in range(n + 1))
            tr.update({'Type': Name('XRef'), 'Size': n + 1, 'W': [1, 4, 2], 'Filter': Name('FlateDecode'), 'DecodeParms': {'Predictor': 12, 'Columns': 7}})
            out += s.body(n, (tr, zlib.compress(pr)), None)
        else:
            out += b'xref\n0 %d\n0000000000 65535 f \n' % n
            for i in range(1, n): out += b'%010d 00000 n \n' % (off[i] + (break_xref or 0))
            out += b'trailer\n' + ser(tr) + b'\n'
        out += b'startxref\n%d\n%%%%EOF\n' % start
        open(path, 'wb').write(out); return bytes(out)
