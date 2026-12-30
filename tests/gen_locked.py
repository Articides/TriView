"""Locks Office files with a password in the ways Office does: python gen_locked.py <folder> <file.docx|pptx>...

Written from Microsoft's description of the formats (MS-CFB, MS-OFFCRYPTO), apart from the reader in the program."""
import sys, os, struct, hashlib, base64, hmac
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pdfwriter import aes
import ctypes, pdfwriter
WORD = 'Grün & 漢字 1!'
le = lambda n: struct.pack('<I', n)
noise = lambda n, seed: b''.join(hashlib.sha256(('%s %d' % (seed, i)).encode()).digest() for i in range(n // 32 + 1))[:n]
fit = lambda b, n: b[:n] if len(b) >= n else b + b'\x36' * (n - len(b))
even = lambda b, n=16: b + bytes(-len(b) % n)

pdfwriter._lib.EVP_aes_192_cbc.restype = ctypes.c_void_p
def cbc(key, iv, d):
    if len(key) != 24: return aes(key, iv, d)
    keep = pdfwriter._lib.EVP_aes_256_cbc; pdfwriter._lib.EVP_aes_256_cbc = pdfwriter._lib.EVP_aes_192_cbc
    try: return aes(key, iv, d)
    finally: pdfwriter._lib.EVP_aes_256_cbc = keep
def ecb(key, d): return b''.join(cbc(key, bytes(16), d[i:i + 16]) for i in range(0, len(d), 16))
def stretch(H, salt, word, n):
    h = H(salt + word.encode('utf-16-le')).digest()
    for i in range(n): h = H(le(i) + h).digest()
    return h

def agile(data, bits, name, rounds, word, salt=16):
    """Office 2010 and later"""
    H = getattr(hashlib, name.lower()); ks, ds, key = noise(16, 'key salt'), noise(16, 'data salt'), noise(bits // 8, 'secret'); h = stretch(H, ks, word, rounds)
    lock = lambda block, d: base64.b64encode(cbc(fit(H(h + bytes.fromhex(block)).digest(), bits // 8), fit(ks, 16), even(d))).decode(); check = noise(salt, 'check')
    body = struct.pack('<Q', len(data)) + b''.join(cbc(key, fit(H(ds + le(i // 4096)).digest(), 16), even(data[i:i + 4096])) for i in range(0, len(data), 4096))
    part = lambda block, d: base64.b64encode(cbc(key, fit(H(ds + bytes.fromhex(block)).digest(), 16), even(d))).decode(); mac = noise(H().digest_size, 'mac'); size = H().digest_size
    common = 'saltSize="%d" blockSize="16" keyBits="%d" hashSize="%d" cipherAlgorithm="AES" cipherChaining="ChainingModeCBC" hashAlgorithm="%s"'
    xml = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\r\n<encryption xmlns="http://schemas.microsoft.com/office/2006/encryption" xmlns:p="http://schemas.microsoft.com/office/2006/keyEncryptor/password" xmlns:c="http://schemas.microsoft.com/office/2006/keyEncryptor/certificate">'
        '<keyData ' + common % (16, bits, size, name) + ' saltValue="%s"/><dataIntegrity encryptedHmacKey="%s" encryptedHmacValue="%s"/>' % (base64.b64encode(ds).decode(), part('5fb2ad010cb9e1f6', mac), part('a0677f02b22c8433', hmac.new(mac, body, H).digest()))
        + '<keyEncryptors><keyEncryptor uri="http://schemas.microsoft.com/office/2006/keyEncryptor/password"><p:encryptedKey spinCount="%d" ' % rounds + common % (salt, bits, size, name)
        + ' saltValue="%s" encryptedVerifierHashInput="%s" encryptedVerifierHashValue="%s" encryptedKeyValue="%s"/></keyEncryptor></keyEncryptors></encryption>' % (base64.b64encode(ks).decode(), lock('fea7d2763b4b9e79', check), lock('d7aa0f6d3061344e', H(check).digest()), lock('146e0be7abacd0d6', key)))
    return struct.pack('<HHI', 4, 4, 0x40) + xml.encode(), body

def standard(data, bits, word):
    """Office 2007"""
    H = hashlib.sha1; salt, check = noise(16, 'salt'), noise(16, 'check'); h = H(stretch(H, salt, word, 50000) + le(0)).digest(); b = h + bytes(44)
    key = (H(bytes(x ^ 0x36 for x in b)).digest() + H(bytes(x ^ 0x5c for x in b)).digest())[:bits // 8]
    head = struct.pack('<8I', 0x24, 0, {128: 0x660E, 192: 0x660F, 256: 0x6610}[bits], 0x8004, bits, 0x18, 0, 0) + 'Microsoft Enhanced RSA and AES Cryptographic Provider\0'.encode('utf-16-le')
    return struct.pack('<HHII', 3, 2, 0x24, len(head)) + head + le(16) + salt + ecb(key, check) + le(20) + ecb(key, even(H(check).digest())), struct.pack('<Q', len(data)) + ecb(key, even(data))

def compound(streams, shift=9, scatter=False):
    """The container. With scatter=True the sectors of the streams lie backwards in the file."""
    size = 1 << shift; sectors = []; fat = {}
    def put(d):
        n = (len(d) + size - 1) // size; at = list(range(len(sectors), len(sectors) + n)); order = at[::-1] if scatter else at; sectors.extend([None] * n)
        for i, s in enumerate(order): sectors[s] = d[i * size:(i + 1) * size].ljust(size, b'\0'); fat[s] = order[i + 1] if i + 1 < n else -2 & 0xffffffff
        return order[0] if n else 0xfffffffe
    little = b''; minifat = []; entries = []
    for name, d in streams:
        if d is None: entries.append((name, 1, 0, 0)); continue
        if len(d) < 4096:
            first = len(little) // 64; n = (len(d) + 63) // 64; little += d.ljust(n * 64, b'\0'); minifat += [first + i + 1 for i in range(n - 1)] + [0xfffffffe] * (n > 0); entries.append((name, 2, first if n else 0xfffffffe, len(d)))
        else: entries.append((name, 2, put(d), len(d)))
    root = put(little); mf = put(b''.join(map(le, minifat)).ljust((len(minifat) * 4 + size - 1) // size * size, b'\xff'))
    def entry(name, kind, first, length, child=0xffffffff, right=0xffffffff): n = name.encode('utf-16-le'); return n.ljust(64, b'\0') + struct.pack('<HBB3I', len(n) + 2 if n else 0, kind, 1, 0xffffffff, right, child) + bytes(36) + struct.pack('<IQ', first, length)
    d = entry('Root Entry', 5, root, len(little), 1) + b''.join(entry(n, k, f, l, right=i + 2 if i + 1 < len(entries) else 0xffffffff) for i, (n, k, f, l) in enumerate(entries)); d += entry('', 0, 0, 0) * (-(len(d) // 128) % (size // 128)); directory = put(d)
    per = size // 4; body = len(sectors); nfat = ndif = 0
    while True:                                                    # the table also describes its own sectors
        a = (body + nfat + ndif + per - 1) // per; b = max(0, -(-(a - 109) // (per - 1)))
        if (a, b) == (nfat, ndif): break
        nfat, ndif = a, b
    for i in range(nfat): fat[body + i] = 0xfffffffd
    for i in range(ndif): fat[body + nfat + i] = 0xfffffffc
    table = b''.join(le(fat.get(i, 0xffffffff)) for i in range(nfat * per)); where = [body + i for i in range(nfat)]; more = where[109:]
    extra = b''.join(b''.join(map(le, (more[i * (per - 1):(i + 1) * (per - 1)] + [0xffffffff] * per)[:per - 1])) + le(body + nfat + i + 1 if i + 1 < ndif else 0xfffffffe) for i in range(ndif))
    head = b'\xd0\xcf\x11\xe0\xa1\xb1\x1a\xe1' + bytes(16) + struct.pack('<HHHHH6x9I', 0x3e, 3 if shift == 9 else 4, 0xfffe, shift, 6, 0 if shift == 9 else (len(d) + size - 1) // size, nfat, directory, 0, 4096, mf, (len(minifat) + per - 1) // per, body + nfat if ndif else 0xfffffffe, ndif) + b''.join(map(le, (where + [0xffffffff] * 109)[:109]))
    return head.ljust(size, b'\0') + b''.join(sectors) + table + extra

def locked(info, body, **k):
    spaces = [('\x06DataSpaces', None), ('Version', noise(76, 'version')), ('DataSpaceMap', noise(112, 'map')), ('DataSpaceInfo', None), ('StrongEncryptionDataSpace', noise(64, 'space')), ('TransformInfo', None), ('\x06Primary', noise(200, 'primary'))]
    return compound([('EncryptionInfo', info), ('EncryptedPackage', body)] + spaces, **k)

if __name__ == '__main__':
    out = sys.argv[1]; os.makedirs(out, exist_ok=True)
    for f in sys.argv[2:]:
        data = open(f, 'rb').read(); base, ext = os.path.splitext(os.path.basename(f)); save = lambda n, d: open(os.path.join(out, base + '_' + n + ext), 'wb').write(d)
        save('2007', locked(*standard(data, 128, WORD))); save('2007_256', locked(*standard(data, 256, WORD), scatter=True))
        save('2010', locked(*agile(data, 128, 'SHA1', 100000, WORD))); save('2016', locked(*agile(data, 256, 'SHA512', 100000, WORD))); save('sha256_192', locked(*agile(data, 192, 'SHA256', 1000, WORD), shift=12)); save('sha384', locked(*agile(data, 256, 'SHA384', 777, WORD, salt=20), scatter=True))
        print(base, 'locked in 6 ways')
