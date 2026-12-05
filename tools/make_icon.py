"""
Generates ProAutoInviter's icon (icon.png, 512x512) from one set of constants.

It keeps the panel language of Chant, MoogleMap, LootView, HitSpark and FateLimit - deep-navy glass
and brass - so the plugins read as siblings. The subject is the plugin itself: a crystal-blue chat
bubble (the message asking for a party) sending a brass invite to a ring of party seats, the next one
lighting up as it lands.

Run from the repository root:  python tools/make_icon.py
"""
import math

from PIL import Image, ImageDraw, ImageFilter

# ---------------------------------------------------------------- palette ------
INK_TOP = (0x1A, 0x24, 0x3A)
INK_BOTTOM = (0x05, 0x08, 0x0F)
GOLD = (0xD6, 0xB0, 0x68)
GOLD_BRIGHT = (0xF6, 0xDE, 0xA2)
GOLD_DEEP = (0x8A, 0x6A, 0x2E)
CRYSTAL = (0x6F, 0xB8, 0xE0)
CRYSTAL_HOT = (0xD8, 0xF2, 0xFF)
GOOD = (0x7C, 0xD3, 0x8B)
LINE = (0x2C, 0x38, 0x4D)

SS = 4                 # supersampling
SIZE = 512
CORNER = 112


def S(v):
    return int(round(v * SS))


def layer():
    return Image.new('RGBA', (SIZE * SS, SIZE * SS), (0, 0, 0, 0))


def rounded_mask():
    m = Image.new('L', (SIZE * SS, SIZE * SS), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, SIZE * SS - 1, SIZE * SS - 1], S(CORNER), fill=255)
    return m


def background():
    img = Image.new('RGBA', (SIZE * SS, SIZE * SS))
    d = ImageDraw.Draw(img)
    for y in range(SIZE * SS):
        t = y / (SIZE * SS - 1)
        c = tuple(int(INK_TOP[i] + (INK_BOTTOM[i] - INK_TOP[i]) * t) for i in range(3))
        d.line([(0, y), (SIZE * SS, y)], fill=c + (255,))
    # Crystal glow behind the bubble, brass glow behind the seats.
    glow = layer()
    g = ImageDraw.Draw(glow)
    g.ellipse([S(40), S(40), S(330), S(300)], fill=CRYSTAL + (70,))
    g.ellipse([S(230), S(220), S(500), S(500)], fill=GOLD + (55,))
    glow = glow.filter(ImageFilter.GaussianBlur(S(60)))
    img.alpha_composite(glow)
    return img


def diamond(d, cx, cy, r, fill, outline, width):
    pts = [(S(cx), S(cy - r)), (S(cx + r), S(cy)), (S(cx), S(cy + r)), (S(cx - r), S(cy))]
    d.polygon(pts, fill=fill)
    if outline:
        d.line(pts + [pts[0]], fill=outline, width=S(width), joint='curve')


def main():
    img = background()

    # ---- chat bubble -------------------------------------------------------
    bubble = layer()
    b = ImageDraw.Draw(bubble)
    box = [S(64), S(70), S(290), S(226)]
    b.rounded_rectangle(box, S(46), fill=(0x0E, 0x1A, 0x2C, 235), outline=CRYSTAL + (255,), width=S(9))
    tail = [(S(110), S(216)), (S(94), S(276)), (S(162), S(218))]
    b.polygon(tail, fill=(0x0E, 0x1A, 0x2C, 235))
    b.line([tail[0], tail[1], tail[2]], fill=CRYSTAL + (255,), width=S(9), joint='curve')
    # three "typing" dots
    for i, x in enumerate((130, 177, 224)):
        r = 15
        col = CRYSTAL_HOT if i == 1 else CRYSTAL
        b.ellipse([S(x - r), S(148 - r), S(x + r), S(148 + r)], fill=col + (255,))
    shadow = bubble.filter(ImageFilter.GaussianBlur(S(10)))
    img.alpha_composite(Image.eval(shadow, lambda v: v // 3))
    img.alpha_composite(bubble)

    # ---- invite streak: brass arc from the bubble to the seats ------------
    streak = layer()
    s = ImageDraw.Draw(streak)
    pts = []
    for k in range(60):
        t = k / 59
        x = 236 + (318 - 236) * t
        y = 256 + (236 - 256) * t - math.sin(t * math.pi) * 34
        pts.append((x, y))
    for k in range(len(pts) - 1):
        t = k / (len(pts) - 1)
        w = 3 + 9 * t
        a = int(60 + 195 * t)
        s.line([(S(pts[k][0]), S(pts[k][1])), (S(pts[k + 1][0]), S(pts[k + 1][1]))], fill=GOLD_BRIGHT + (a,), width=S(w))
    img.alpha_composite(streak.filter(ImageFilter.GaussianBlur(S(1.2))))

    # ---- party seats: a ring of eight diamonds ----------------------------
    seats = layer()
    d = ImageDraw.Draw(seats)
    cx, cy, R = 330, 332, 88
    d.ellipse([S(cx - R), S(cy - R), S(cx + R), S(cy + R)], outline=GOLD_DEEP + (200,), width=S(5))
    filled = 5
    for i in range(8):
        a = -math.pi / 2 + i * (2 * math.pi / 8)
        x = cx + math.cos(a) * R
        y = cy + math.sin(a) * R
        if i < filled:
            diamond(d, x, y, 21, GOLD + (255,), GOLD_BRIGHT + (255,), 3)
        elif i == filled:
            # The seat being filled right now.
            diamond(d, x, y, 25, GOOD + (255,), (0xDA, 0xFF, 0xE0, 255), 3)
        else:
            diamond(d, x, y, 19, (0x13, 0x19, 0x26, 255), LINE + (255,), 4)
    # plus in the middle: the invite
    d.rounded_rectangle([S(cx - 9), S(cy - 34), S(cx + 9), S(cy + 34)], S(6), fill=GOLD_BRIGHT + (255,))
    d.rounded_rectangle([S(cx - 34), S(cy - 9), S(cx + 34), S(cy + 9)], S(6), fill=GOLD_BRIGHT + (255,))

    glow = seats.filter(ImageFilter.GaussianBlur(S(14)))
    img.alpha_composite(Image.eval(glow, lambda v: v // 2))
    img.alpha_composite(seats)

    # Seat glow for the one being filled.
    a = -math.pi / 2 + filled * (2 * math.pi / 8)
    gx, gy = cx + math.cos(a) * R, cy + math.sin(a) * R
    halo = layer()
    ImageDraw.Draw(halo).ellipse([S(gx - 48), S(gy - 48), S(gx + 48), S(gy + 48)], fill=GOOD + (110,))
    img.alpha_composite(halo.filter(ImageFilter.GaussianBlur(S(18))))

    # ---- brass frame -------------------------------------------------------
    frame = layer()
    ImageDraw.Draw(frame).rounded_rectangle([S(6), S(6), S(SIZE - 6), S(SIZE - 6)], S(CORNER - 6),
                                            outline=GOLD + (210,), width=S(6))
    img.alpha_composite(frame)

    out = Image.new('RGBA', img.size, (0, 0, 0, 0))
    out.paste(img, (0, 0), rounded_mask())
    out = out.resize((SIZE, SIZE), Image.LANCZOS)
    out.save('icon.png')
    print('icon.png written')


if __name__ == '__main__':
    main()
