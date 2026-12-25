"""Draws snowfall.ico: a snow-capped monitor with a snowflake. Needs Pillow. Usage: python make_icon.py [preview.png]"""
import math, os, sys
from PIL import Image, ImageDraw, ImageFilter
N = 1024

def art(simple):
    im = Image.new('RGBA', (N, N)); d = ImageDraw.Draw(im); bottom = 800; edge = 74 if simple else 50
    d.polygon([(420, bottom - 10), (604, bottom - 10), (640, 925), (384, 925)], fill=(120, 132, 150, 255))      # stand
    d.rounded_rectangle((270, 905, 754, 975), 35, fill=(160, 172, 190, 255))
    d.rounded_rectangle((30, 150, N - 30, bottom), 80, fill=(38, 46, 62, 255))                                   # frame
    x0, y0, x1, y1 = 30 + edge, 150 + edge, N - 30 - edge, bottom - edge
    screen = Image.new('RGBA', (N, N)); g = ImageDraw.Draw(screen)
    for y in range(y0, y1): t = (y - y0) / (y1 - y0); g.line((0, y, N, y), fill=(int(30 + 60 * t), int(95 + 90 * t), int(205 + 45 * t), 255))
    mask = Image.new('L', (N, N)); ImageDraw.Draw(mask).rounded_rectangle((x0, y0, x1, y1), 40, fill=255); im.paste(screen, (0, 0), mask)
    cx, cy, r, w = N / 2, (y0 + y1) / 2 + 24, 205 if simple else 200, 74 if simple else 38
    def line(a, b, w):
        d.line((*a, *b), fill=(255,) * 4, width=w)
        for p in (a, b): d.ellipse((p[0] - w / 2, p[1] - w / 2, p[0] + w / 2, p[1] + w / 2), fill=(255,) * 4)
    for k in range(6):
        a = math.pi / 2 + k * math.pi / 3; at = lambda q: (cx + q * math.cos(a), cy + q * math.sin(a)); line((cx, cy), at(r), w)
        if simple: continue
        for q in (0.42, 0.7):
            p = at(r * q)
            for s in (-1, 1): line(p, (p[0] + r * .3 * math.cos(a + s * .95), p[1] + r * .3 * math.sin(a + s * .95)), int(w * .85))
    if not simple:
        for x, y, q in ((170, 330, 15), (250, 560, 20), (800, 340, 20), (870, 560, 15), (770, 640, 13), (160, 660, 12)): d.ellipse((x - q, y - q, x + q, y + q), fill=(255, 255, 255, 230))
    top = [(x, 215 - 165 * math.sqrt(max(0, 1 - (2 * (x - 8) / (N - 16) - 1) ** 4)) + 14 * math.sin(x / 108)) for x in range(8, N - 7, 4)]
    low = [(x, 222 + 34 * math.sin(x / 62) + 22 * math.sin(x / 33 + 1)) for x in range(N - 8, 7, -4)]
    cap = Image.new('L', (N, N)); ImageDraw.Draw(cap).polygon(top + low, fill=255); cap = cap.filter(ImageFilter.GaussianBlur(5)).point(lambda v: min(255, max(0, (v - 110) * 8)))
    snow = Image.new('RGBA', (N, N)); g = ImageDraw.Draw(snow)
    for y in range(N): t = min(1, max(0, (y - 60) / 220)); g.line((0, y, N, y), fill=(int(255 - 65 * t * t), int(255 - 38 * t * t), 255, 255))
    im.paste(snow, (0, 0), cap); return im

full, small = art(False), art(True); sizes = [256, 128, 64, 48, 32, 24, 16]
ims = [(full if s >= 48 else small).resize((s, s), Image.LANCZOS) for s in sizes]
ims[0].save(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'snowfall.ico'), sizes=[(s, s) for s in sizes], append_images=ims[1:])
if len(sys.argv) > 1:
    o = Image.new('RGB', (720, 420), (60, 60, 66)); x = 10
    for i in ims: o.paste(i, (x, 10), i); x += i.width + 14
    x = 10
    for i in ims[4:]: b = i.resize((i.width * 4, i.height * 4), 0); o.paste(b, (x, 285), b); x += b.width + 14
    o.save(sys.argv[1])
