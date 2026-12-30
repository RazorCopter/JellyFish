"""Genera i loghi di Jellyfish: SVG delle proposte e PNG/ICO usati dall'interfaccia.

Solo libreria standard. Uso, da web/:  python -I branding/genera.py
Il logo definitivo (E, Medusa con play: ridisegno vettoriale dell'immagine scelta dal proprietario)
e' indicato da SCELTA; a 16 px usa la sua variante "piccola".
"""
import math
import struct
import zlib
from pathlib import Path

WEB = Path(__file__).resolve().parent.parent
PROPOSTE = WEB / "branding" / "proposte"
ASSET = WEB / "src" / "assets" / "branding"
SCELTA = "play"
SFONDO = (16, 16, 16)

# --- geometria: comandi M, L, C, Z su una griglia 100x100 ---------------


def flatten(cmds, steps=24):
    """Restituisce i sottotracciati come liste di punti."""
    paths, cur = [], []
    for op, *a in cmds:
        if op == "M":
            if cur:
                paths.append(cur)
            cur = [(a[0], a[1])]
        elif op == "L":
            cur.append((a[0], a[1]))
        elif op == "C":
            x0, y0 = cur[-1]
            x1, y1, x2, y2, x3, y3 = a
            for i in range(1, steps + 1):
                t = i / steps
                u = 1 - t
                cur.append((u**3 * x0 + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t**3 * x3,
                            u**3 * y0 + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t**3 * y3))
        elif op == "Z":
            cur.append(cur[0])
    if cur:
        paths.append(cur)
    return paths


def path_d(cmds):
    return " ".join(op + " ".join(f"{v:g}" for v in a) for op, *a in cmds)


def fill(cmds):
    return {"cmds": cmds, "width": 0}


def stroke(cmds, width):
    return {"cmds": cmds, "width": width}


def wave(x, y0, y1, amp):
    """Tentacolo: una S verticale da y0 a y1."""
    h = y1 - y0
    return [("M", x, y0),
            ("C", x - amp, y0 + h * 0.25, x - amp, y0 + h * 0.25, x, y0 + h * 0.5),
            ("C", x + amp, y0 + h * 0.75, x + amp, y0 + h * 0.75, x, y1)]


def tinta(forma, sopra, sotto, y0=0, y1=100):
    """Forma con una sfumatura propria, da y0 a y1."""
    return {**forma, "colori": (sopra, sotto), "y": (y0, y1)}


def tentacolo(x, amp, fine):
    """Due onde in fila, dall'orlo della campana fino a fine."""
    h = (fine - 52) / 2
    meta = 52 + h
    return [("M", x, 52),
            ("C", x - amp, 52 + h * 0.3, x - amp, 52 + h * 0.7, x, meta),
            ("C", x + amp, meta + h * 0.3, x + amp, meta + h * 0.7, x, fine)]


def medusa():
    ciano = ((120, 240, 238), (26, 176, 214))
    viola = ((236, 54, 214), (72, 92, 238))
    # La prima forma e' quella in primo piano: riflesso, campana, tentacoli.
    riflesso = tinta(stroke([("M", 23, 33), ("C", 26, 21, 34, 14, 44, 12)], 4.5), (232, 255, 255), (232, 255, 255))
    campana = tinta(fill([("M", 11, 46), ("C", 11, 20, 28, 4, 50, 4), ("C", 72, 4, 89, 20, 89, 46),
                          ("C", 89, 53, 83, 57, 75, 55), ("C", 69, 60, 61, 60, 56, 56),
                          ("C", 52, 59, 46, 59, 42, 56), ("C", 37, 60, 30, 60, 25, 55),
                          ("C", 17, 57, 11, 53, 11, 46), ("Z",)]), *ciano, 4, 58)
    bracci = [tinta(stroke(tentacolo(x, amp, fine), 6), *viola, 52, 96)
              for x, amp, fine in ((26, 6, 90), (42, 6, 97), (58, 6, 97), (74, 6, 90))]
    return [riflesso, campana, *bracci]


def medusa_piccola():
    """Per i 16 px: campana e tre tentacoli sui pixel."""
    ciano = ((120, 240, 238), (26, 176, 214))
    viola = ((236, 54, 214), (110, 80, 236))
    forme = cupola_piccola()
    return [tinta(forme[0], *ciano, 6, 56)] + [tinta(f, *viola, 62, 94) for f in forme[1:]]


LOGHI = {
    "cupola": {
        "nome": "Cupola",
        "idea": "Campana piena con tre tentacoli ondulati.",
        "colori": ((34, 211, 190), (13, 138, 128)),
        "forme": [
            fill([("M", 8, 52), ("C", 8, 22, 26, 6, 50, 6), ("C", 74, 6, 92, 22, 92, 52),
                  ("C", 92, 58, 88, 60, 82, 60), ("L", 18, 60), ("C", 12, 60, 8, 58, 8, 52), ("Z",)]),
            stroke(wave(27, 70, 93, 6), 12),
            stroke(wave(50, 70, 93, 6), 12),
            stroke(wave(73, 70, 93, 6), 12),
        ],
    },
    "onde": {
        "nome": "Onde",
        "idea": "Campana disegnata come onde concentriche, per un server che diffonde.",
        "colori": ((255, 138, 101), (222, 62, 98)),
        "forme": [
            stroke([("M", 9, 56), ("C", 9, 26, 27, 9, 50, 9), ("C", 73, 9, 91, 26, 91, 56)], 12),
            stroke([("M", 30, 56), ("C", 30, 40, 38, 31, 50, 31), ("C", 62, 31, 70, 40, 70, 56)], 12),
            stroke(wave(30, 70, 92, 6), 10),
            stroke([("M", 50, 56), ("L", 50, 92)], 10),
            stroke(wave(70, 70, 92, -6), 10),
        ],
    },
    "gancio": {
        "nome": "Gancio J",
        "idea": "La campana e un tentacolo a gancio formano la J di Jellyfish.",
        "colori": ((250, 184, 52), (228, 106, 18)),
        "forme": [
            fill([("M", 10, 44), ("C", 10, 20, 28, 6, 50, 6), ("C", 72, 6, 90, 20, 90, 44),
                  ("C", 90, 50, 86, 51, 80, 51), ("L", 20, 51), ("C", 14, 51, 10, 50, 10, 44), ("Z",)]),
            stroke([("M", 62, 48), ("L", 62, 72), ("C", 62, 98, 26, 98, 24, 76)], 16),
        ],
    },
}



def rect(x0, y0, x1, y1):
    """Rettangolo in pixel di una griglia 16x16."""
    u = 100 / 16
    return fill([("M", x0 * u, y0 * u), ("L", x1 * u, y0 * u), ("L", x1 * u, y1 * u), ("L", x0 * u, y1 * u), ("Z",)])


def cupola_piccola():
    """Lo stesso disegno per i 16 px: bordi sui pixel, tentacoli di 2 px con l'onda a scatti di 1 px."""
    u = 100 / 16
    dome = [("M", 1, 7.5), ("C", 1, 3.6, 4, 1, 8, 1), ("C", 12, 1, 15, 3.6, 15, 7.5),
            ("C", 15, 8.6, 14.5, 9, 13.5, 9), ("L", 2.5, 9), ("C", 1.5, 9, 1, 8.6, 1, 7.5), ("Z",)]
    shapes = [fill([(op, *[v * u for v in a]) for op, *a in dome])]
    for x in (3, 7, 11):
        # righe 10-15: centro, sinistra, centro, destra, centro
        for row, shift in ((10, 0), (11, -1), (12, 0), (13, 1), (14, 0)):
            shapes.append(rect(x + shift, row, x + shift + 2, row + 1))
    return shapes


LOGHI["medusa"] = {
    "nome": "Medusa",
    "idea": "Campana turchese e quattro tentacoli ondulati viola e blu.",
    "colori": ((120, 240, 238), (72, 92, 238)),
    "forme": medusa(),
    "piccola": medusa_piccola(),
}

def px(cmds, mirror=False):
    """Coordinate dell'immagine di riferimento (1024 px) portate sulla griglia 100x100."""
    k = 94 / 754

    def point(i, v):
        if i % 2:
            return round((v - 144) * k + 3, 2)
        return round(((1023 - v if mirror else v) - 511.5) * k + 50, 2)
    return [(op, *[point(i, v) for i, v in enumerate(a)]) for op, *a in cmds]


def medusa_play():
    fuori = [("M", 346, 480), ("L", 405, 480), ("C", 408, 540, 385, 570, 368, 600),
             ("C", 350, 632, 350, 655, 355, 672), ("C", 362, 700, 398, 740, 398, 780),
             ("C", 398, 820, 375, 845, 350, 866), ("C", 372, 820, 366, 800, 348, 770),
             ("C", 325, 735, 298, 700, 298, 655), ("C", 298, 600, 345, 570, 350, 520),
             ("C", 352, 505, 349, 490, 346, 480), ("Z",)]
    dentro = [("M", 433, 495), ("L", 497, 495), ("C", 500, 560, 470, 600, 455, 630),
              ("C", 440, 665, 460, 690, 475, 715), ("C", 500, 755, 500, 790, 488, 825),
              ("C", 478, 855, 470, 875, 483, 898), ("C", 450, 880, 440, 850, 441, 822),
              ("C", 443, 795, 452, 790, 450, 760), ("C", 448, 725, 400, 695, 401, 645),
              ("C", 402, 600, 440, 570, 437, 520), ("Z",)]
    play = [("M", 440, 250), ("C", 440, 228, 456, 220, 474, 229), ("L", 592, 297),
            ("C", 608, 306, 608, 320, 592, 329), ("L", 474, 397), ("C", 456, 406, 440, 398, 440, 376), ("Z",)]
    campana = [("M", 249, 385), ("C", 249, 330, 330, 144, 508, 144), ("C", 690, 144, 768, 330, 768, 385),
               ("C", 768, 420, 748, 438, 715, 446), ("C", 650, 458, 580, 465, 508, 465),
               ("C", 436, 465, 366, 458, 302, 446), ("C", 268, 438, 249, 420, 249, 385), ("Z",)]
    orlo = [("M", 302, 446), ("C", 366, 458, 436, 465, 508, 465), ("C", 580, 465, 650, 458, 718, 446),
            ("C", 690, 490, 600, 511, 510, 511), ("C", 420, 511, 325, 490, 302, 446), ("Z",)]

    def y(v):
        return px([("M", 0, v)])[0][2]

    bianco = (255, 255, 255)
    bracci = [tinta(fill(px(c, mirror)), (255, 16, 222), (24, 184, 250), y(520), y(870))
              for c in (fuori, dentro) for mirror in (False, True)]
    # La prima forma e' quella in primo piano.
    return [tinta(fill(px(play)), bianco, bianco),
            tinta(fill(px(campana)), (90, 250, 212), (0, 180, 236), y(144), y(465)),
            tinta(fill(px(orlo)), (28, 246, 232), (70, 250, 232), y(446), y(511)),
            *bracci]


def play_piccola():
    """Per i 16 px: campana, play e tre tentacoli sui pixel."""
    u = 100 / 16
    bianco = (255, 255, 255)
    play = fill([("M", 6 * u, 2.5 * u), ("L", 11 * u, 5.25 * u), ("L", 6 * u, 8 * u), ("Z",)])
    return [tinta(play, bianco, bianco), *medusa_piccola()]


LOGHI["play"] = {
    "nome": "Medusa con play",
    "idea": "Campana turchese con il pulsante play e quattro tentacoli ondulati viola e blu.",
    "colori": ((90, 250, 212), (24, 184, 250)),
    "forme": medusa_play(),
    "piccola": play_piccola(),
}


# Lettere di "Jellyfish": tratti geometrici originali, linea di base 70. (larghezza, tracciati)
LETTERE = {
    "J": (30, [[("M", 26, 12), ("L", 26, 52), ("C", 26, 76, 2, 76, 2, 56)]]),
    "e": (34, [[("M", 3, 52), ("L", 31, 52), ("C", 31, 28, 3, 28, 3, 52), ("C", 3, 72, 22, 76, 30, 66)]]),
    "l": (6, [[("M", 3, 12), ("L", 3, 70)]]),
    "y": (32, [[("M", 3, 36), ("L", 17, 68)], [("M", 31, 36), ("L", 17, 68), ("L", 8, 88)]]),
    "f": (22, [[("M", 8, 70), ("L", 8, 26), ("C", 8, 14, 14, 10, 22, 13)], [("M", 1, 36), ("L", 20, 36)]]),
    "i": (6, [[("M", 3, 36), ("L", 3, 70)], [("M", 3, 17), ("L", 3, 18)]]),
    "s": (28, [[("M", 25, 39), ("C", 16, 32, 3, 34, 3, 44), ("C", 3, 55, 26, 50, 26, 61),
                ("C", 26, 72, 10, 74, 2, 67)]]),
    "h": (30, [[("M", 3, 12), ("L", 3, 70)], [("M", 3, 48), ("C", 9, 33, 27, 32, 27, 48), ("L", 27, 70)]]),
}


def wordmark(x, scale, y):
    """Tracciati della scritta, traslati e scalati. Restituisce (forme, larghezza finale)."""
    shapes = []
    for ch in "Jellyfish":
        width, strokes = LETTERE[ch]
        for cmds in strokes:
            moved = [(op, *[v * scale + (x if i % 2 == 0 else y) for i, v in enumerate(a)]) for op, *a in cmds]
            shapes.append(stroke(moved, 7 * scale))
        x += (width + 13) * scale
    return shapes, x - 13 * scale


# --- SVG ---------------------------------------------------------------


def hexc(c):
    return "#%02x%02x%02x" % c


def svg_shapes(shapes, paint):
    out = []
    for s in shapes:
        d = path_d(s["cmds"])
        if s["width"]:
            out.append(f'<path d="{d}" fill="none" stroke="{paint}" stroke-width="{s["width"]:g}" '
                       'stroke-linecap="round" stroke-linejoin="round"/>')
        else:
            out.append(f'<path d="{d}" fill="{paint}"/>')
    return "\n  ".join(out)


def sfumature(logo, forme):
    """Raggruppa le forme consecutive con la stessa sfumatura: (forme, colori, y0, y1)."""
    gruppi = []
    for forma in forme:
        chiave = (forma.get("colori", logo["colori"]), forma.get("y", (0, 100)))
        if not gruppi or gruppi[-1][1] != chiave:
            gruppi.append(([], chiave))
        gruppi[-1][0].append(forma)
    return [(f, colori, y[0], y[1]) for f, (colori, y) in gruppi]


def svg_logo(logo):
    defs, corpo = [], []
    # In SVG l'ultimo disegnato sta sopra: si parte dallo sfondo.
    for n, (forme, (sopra, sotto), y0, y1) in enumerate(reversed(sfumature(logo, logo["forme"]))):
        defs.append(f'<linearGradient id="g{n}" gradientUnits="userSpaceOnUse" x1="0" y1="{y0}" x2="0" y2="{y1}">'
                    f'<stop offset="0" stop-color="{hexc(sopra)}"/><stop offset="1" stop-color="{hexc(sotto)}"/>'
                    '</linearGradient>')
        corpo.append(svg_shapes(forme, f"url(#g{n})"))
    return ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">\n'
            f'  <title>Jellyfish - {logo["nome"]}</title>\n'
            f'  <defs>{"".join(defs)}</defs>\n  ' + "\n  ".join(corpo) + "\n</svg>\n")


# --- raster -------------------------------------------------------------


def circle(cx, cy, r, n=32):
    return [(cx + r * math.cos(2 * math.pi * i / n), cy + r * math.sin(2 * math.pi * i / n)) for i in range(n + 1)]


def polygons(shape):
    paths = flatten(shape["cmds"])
    if not shape["width"]:
        return [paths]  # un unico riempimento pari-dispari
    half = shape["width"] / 2
    result = []
    for pts in paths:
        for p in pts:
            result.append([circle(p[0], p[1], half)])
        for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
            length = math.hypot(x1 - x0, y1 - y0)
            if length:
                nx, ny = -(y1 - y0) / length * half, (x1 - x0) / length * half
                result.append([[(x0 + nx, y0 + ny), (x1 + nx, y1 + ny), (x1 - nx, y1 - ny),
                                (x0 - nx, y0 - ny), (x0 + nx, y0 + ny)]])
    return result


def paint_mask(mask, w, h, contours):
    edges = [(a, b) for c in contours for a, b in zip(c, c[1:]) if a[1] != b[1]]
    if not edges:
        return
    lo = max(0, int(min(min(a[1], b[1]) for a, b in edges)))
    hi = min(h - 1, int(max(max(a[1], b[1]) for a, b in edges)) + 1)
    for row in range(lo, hi + 1):
        y = row + 0.5
        xs = sorted(a[0] + (y - a[1]) * (b[0] - a[0]) / (b[1] - a[1])
                    for a, b in edges if (a[1] <= y) != (b[1] <= y))
        for left, right in zip(xs[::2], xs[1::2]):
            i, j = max(0, math.ceil(left - 0.5)), min(w, math.ceil(right - 0.5))
            if j > i:
                mask[row * w + i:row * w + j] = b"\x01" * (j - i)


def render(w, h, layers, background=None, ss=4):
    """layers: (forme, funzione colore(y in pixel finali), scala, dx, dy). Restituisce RGBA."""
    W, H = w * ss, h * ss
    acc = [[0, 0, 0, 0] for _ in range(w * h)]
    masks = []
    for shapes, color, scale, dx, dy in layers:
        mask = bytearray(W * H)
        for shape in shapes:
            for group in polygons(shape):
                paint_mask(mask, W, H, [[((x * scale + dx) * ss, (y * scale + dy) * ss) for x, y in c]
                                        for c in group])
        masks.append((mask, color))
    out = bytearray()
    for py in range(h):
        colors = [color(py + 0.5) for _, color in masks]
        for px in range(w):
            r = g = b = hit = 0
            for sy in range(py * ss, (py + 1) * ss):
                start = sy * W + px * ss
                for k in range(start, start + ss):
                    for (mask, _), c in zip(masks, colors):
                        if mask[k]:
                            r, g, b, hit = r + c[0], g + c[1], b + c[2], hit + 1
                            break
            total = ss * ss
            if background:
                miss = total - hit
                out += bytes(((r + background[0] * miss) // total, (g + background[1] * miss) // total,
                              (b + background[2] * miss) // total, 255))
            elif hit:
                out += bytes((r // hit, g // hit, b // hit, 255 * hit // total))
            else:
                out += b"\x00\x00\x00\x00"
    return bytes(out)


def png(w, h, rgba):
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data))
    rows = b"".join(b"\x00" + rgba[y * w * 4:(y + 1) * w * 4] for y in range(h))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b""))


def ico(images):
    head = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = data = b""
    for size, blob in images:
        entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
        data += blob
    return head + entries + data


def layers_for(logo, forme, scale, dx, dy):
    def colore(sopra, sotto, y0, y1):
        def color(y):
            t = min(1, max(0, ((y - dy) / scale - y0) / (y1 - y0)))
            return tuple(round(a + (b - a) * t) for a, b in zip(sopra, sotto))
        return color
    return [(gruppo, colore(*colori, y0, y1), scale, dx, dy) for gruppo, colori, y0, y1 in sfumature(logo, forme)]


def icon_png(logo, size, margin=0.0, background=None, forme=None):
    scale, d = size * (1 - 2 * margin) / 100, size * margin
    return png(size, size, render(size, size, layers_for(logo, forme or logo["forme"], scale, d, d), background))


def small_png(logo):
    return icon_png(logo, 16, forme=logo.get("piccola") or cupola_piccola())


def main():
    PROPOSTE.mkdir(parents=True, exist_ok=True)
    (ASSET / "favicons").mkdir(parents=True, exist_ok=True)
    for key, logo in LOGHI.items():
        (PROPOSTE / f"{key}.svg").write_text(svg_logo(logo), encoding="utf-8", newline="\n")

    logo = LOGHI[SCELTA]
    (ASSET / "icon.svg").write_text(svg_logo(logo), encoding="utf-8", newline="\n")
    (ASSET / "icon-transparent.png").write_bytes(icon_png(logo, 512))
    fav = ASSET / "favicons"
    # Le icone per app installata hanno fondo pieno e margine di sicurezza.
    for name, size in (("touchicon.png", 180), ("touchicon72.png", 72), ("touchicon114.png", 114),
                       ("touchicon144.png", 144), ("touchicon512.png", 512)):
        (fav / name).write_bytes(icon_png(logo, size, 0.12, SFONDO))
    (fav / "favicon.ico").write_bytes(ico([(16, small_png(logo)), (32, icon_png(logo, 32)), (48, icon_png(logo, 48))]))
    (PROPOSTE / f"{SCELTA}-16.png").write_bytes(small_png(logo))

    # banner-light = scritta chiara (temi scuri); banner-dark = scritta scura (temi chiari).
    w, h = 1300, 378
    words, end = wordmark(0, 2.6, 0)
    left = (w - (300 + 50 + end)) / 2
    for name, ink in (("banner-light.png", (255, 255, 255)), ("banner-dark.png", (32, 32, 32))):
        layers = [*layers_for(logo, logo["forme"], 3.0, left, 39),
                  (words, lambda _y, c=ink: c, 1, left + 350, 70)]
        (ASSET / name).write_bytes(png(w, h, render(w, h, layers, ss=3)))

    print("ok")


if __name__ == "__main__":
    main()
