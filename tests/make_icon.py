"""Draws the program icon: a green file drawer with three index tabs, one for each kind of file. Usage: python make_icon.py out.ico [preview.png]"""
import io, struct, sys
from PIL import Image, ImageDraw

GREEN, BLUE, ORANGE, RED, YELLOW, INK = (29, 74, 60), (54, 124, 190), (226, 108, 40), (200, 44, 50), (245, 189, 31), (29, 58, 50)


def picture(size):
    """All edges lie on whole pixels, so that the small pictures are as sharp as the large ones."""
    im = Image.new("RGBA", (size, size), (0, 0, 0, 0)); d = ImageDraw.Draw(im); u = size / 16
    def box(x0, y0, x1, y1, color): d.rectangle((round(x0 * u), round(y0 * u), round(x1 * u) - 1, round(y1 * u) - 1), fill=color + (255,))
    # The three tabs stand behind each other like index cards, each a little lower.
    box(1, 1, 6, 9, BLUE); box(6, 2, 11, 9, ORANGE); box(11, 3, 15, 9, RED)
    box(1, 6, 15, 15, GREEN); box(4, 9, 12, 12, YELLOW)
    if size >= 48: box(5, 10, 9.5, 11, INK)
    return im


def bmp(im):
    """An icon picture in the old form, which every part of Windows understands."""
    w, h = im.size; px = im.tobytes("raw", "BGRA"); rows = [px[y * w * 4:(y + 1) * w * 4] for y in range(h)][::-1]; stride = (w + 31) // 32 * 4; mask = bytearray(stride * h); al = im.getchannel("A").load()
    for y in range(h):
        for x in range(w):
            if al[x, h - 1 - y] == 0: mask[y * stride + x // 8] |= 128 >> (x % 8)
    return struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0) + b"".join(rows) + bytes(mask)


def main():
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]; data = []
    for s in sizes:
        im = picture(s)
        if s < 128: data.append(bmp(im))
        else:
            b = io.BytesIO(); im.save(b, "PNG", optimize=True); data.append(b.getvalue())
    out = struct.pack("<HHH", 0, 1, len(sizes)); at = 6 + 16 * len(sizes)
    for s, d in zip(sizes, data): out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(d), at); at += len(d)
    open(sys.argv[1], "wb").write(out + b"".join(data)); print("icon:", at, "bytes")
    if len(sys.argv) > 2:
        m = Image.new("RGB", (900, 560), (245, 245, 245)); d = ImageDraw.Draw(m); d.rectangle((0, 280, 900, 560), fill=(30, 32, 36))
        for row in (0, 280):
            x = 10
            for s in (256, 128, 64, 48, 40, 32, 24, 20, 16): p = picture(s); m.paste(p, (x, row + 12), p); x += s + 14
            x = 290
            for s in (16, 24, 32): p = picture(s).resize((s * 4, s * 4), Image.NEAREST); m.paste(p, (x, row + 146), p); x += s * 4 + 20
        m.save(sys.argv[2])


main()
