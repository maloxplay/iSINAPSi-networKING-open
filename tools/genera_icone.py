#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-only
"""Icona e logo di iSINAPSi networKING (stessa regola del marchio della famiglia iSINAPSi, come PCXX1):
VARIANTE 1 INVERTITA (scelta da Manuele, 12/12/2026): riquadro arrotondato verde acido #B0FF00, "iS" grande viola #6D28D9,
sotto "networKING" più piccolo (stesso viola). Da 64 px in giù solo "iS" più grande con una striscia viola in basso (il testo sarebbe illeggibile).
Lo sfondo della pagina di benvenuto dell'installer resta viola.
Disegno a 2048 px ridotto con Lanczos; font DejaVu Sans Bold. Genera anche le bitmap della procedura NSIS.
  python3 tools/genera_icone.py                 -> scrive in src/assets e installer/
  python3 tools/genera_icone.py --anteprima DIR -> scrive solo in DIR"""
from PIL import Image, ImageDraw, ImageFont
import argparse, os
ap = argparse.ArgumentParser()
ap.add_argument('--testo', default='networKING')
ap.add_argument('--anteprima', default='')
A = ap.parse_args()
R = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
ASSETS = A.anteprima or os.path.join(R, 'src', 'assets')
INST = A.anteprima or os.path.join(R, 'installer')
os.makedirs(ASSETS, exist_ok=True); os.makedirs(INST, exist_ok=True)
PURPLE, GREEN, DARK, WHITE = (0x6D, 0x28, 0xD9), (0xB0, 0xFF, 0x00), (0x0F, 0x17, 0x2A), (255, 255, 255)
FONT = '/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf'
FONTR = '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf'
S = 2048

def fit(d, text, size, maxw, font=FONT):
    while size > 40:
        l, t, r, b = d.textbbox((0, 0), text, font=ImageFont.truetype(font, size))
        if r - l <= maxw: break
        size -= 8
    return size

def centered(d, w, y, text, size, fill, font=FONT):
    f = ImageFont.truetype(font, size)
    l, t, r, b = d.textbbox((0, 0), text, font=f)
    d.text(((w - (r - l)) / 2 - l, y - t), text, font=f, fill=fill)

def big():
    im = Image.new('RGBA', (S, S), (0, 0, 0, 0)); d = ImageDraw.Draw(im)
    d.rounded_rectangle((0, 0, S - 1, S - 1), radius=S * 0.2, fill=GREEN)
    centered(d, S, 300, 'iS', 1050, PURPLE)
    centered(d, S, 1480, A.testo, fit(d, A.testo, 330, S * 0.84), PURPLE)
    return im

def small():
    im = Image.new('RGBA', (S, S), (0, 0, 0, 0)); d = ImageDraw.Draw(im)
    d.rounded_rectangle((0, 0, S - 1, S - 1), radius=S * 0.2, fill=GREEN)
    centered(d, S, 330, 'iS', 1300, PURPLE)
    d.rounded_rectangle((S * 0.12, S * 0.80, S * 0.88, S * 0.92), radius=S * 0.05, fill=PURPLE)
    return im

b, s = big(), small()
b.resize((512, 512), Image.LANCZOS).save(os.path.join(ASSETS, 'logo.png'))
frames = [(b if n > 64 else s).resize((n, n), Image.LANCZOS) for n in (256, 128, 64, 48, 32, 24, 16)]
frames[0].save(os.path.join(ASSETS, 'app.ico'), sizes=[(f.width, f.height) for f in frames], append_images=frames[1:])

# Bitmap NSIS (MUI2): intestazione 150x57 e pagina di benvenuto 164x314, BMP 24 bit.
h = Image.new('RGB', (150, 57), WHITE)
h.paste(b.resize((49, 49), Image.LANCZOS), (97, 4), b.resize((49, 49), Image.LANCZOS))
h.save(os.path.join(INST, 'header.bmp'))
W, H = 164 * 4, 314 * 4
wz = Image.new('RGB', (W, H), PURPLE); d = ImageDraw.Draw(wz)
logo = b.resize((440, 440), Image.LANCZOS); wz.paste(logo, ((W - 440) // 2, 150), logo)
centered(d, W, 680, 'iSINAPSi', 86, WHITE)
centered(d, W, 790, 'networKING', 86, GREEN)
centered(d, W, 930, 'il coltellino svizzero', 40, WHITE, FONTR)
centered(d, W, 985, 'per le reti', 40, WHITE, FONTR)
d.rectangle((0, H - 18, W, H), fill=GREEN)
centered(d, W, H - 120, 'iSINAPSi · developed by Manuele Cesarini overnext', fit(d, 'iSINAPSi · developed by Manuele Cesarini overnext', 30, W * 0.9, FONTR), GREEN, FONTR)
wz.resize((164, 314), Image.LANCZOS).save(os.path.join(INST, 'welcome.bmp'))
print('ok', ASSETS, INST)
