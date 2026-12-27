"""Convierte los dibujos en imágenes fijas para la tablet: mostrar una imagen le cuesta mucho menos que dibujar vectores.

Uso: python arte.py [ruta a scene.ts]     (necesita Pillow, numpy y Chrome)

Siempre convierte pc/icono.svg y pc/dibujos/*.svg. Si encuentra el tema Fuyu Glass, que es privado, saca además de ahí el cielo
y sus personajes. Esos personajes son fan art de otros artistas: quedan fuera de git (ver .gitignore).
"""
import json
import re
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

W, H = 1024, 600
ALTO = 330  # alto máximo de un personaje en el panel
UI = Path(__file__).parent / "ui"
CHROME = r"C:\Program Files\Google\Chrome\Application\chrome.exe"
TEMAS = Path.home() / ".claude/plugins/cache/claude-setup/fuyu-glass"


def escena(ruta):
    t = ruta.read_text(encoding="utf-8")

    def constante(nombre):
        linea = re.search(rf"^export const {nombre}\b[^=]*= (.*)$", t, re.M).group(1)
        return json.loads(linea.rstrip(";"))

    return constante("PRE"), constante("POST"), constante("GIRLS")


def quieto(svg):
    return svg.replace("(prefers-reduced-motion:reduce)", "all")


def foto(carpeta, nombre, cuerpo, w, h, fondo="00000000"):
    pagina = carpeta / f"{nombre}.html"
    pagina.write_text(f"<!doctype html><meta charset=utf-8><style>html,body{{margin:0;overflow:hidden}}svg{{display:block}}</style>{cuerpo}", encoding="utf-8")
    png = carpeta / f"{nombre}.png"
    subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--hide-scrollbars", f"--user-data-dir={carpeta / ('perfil-' + nombre)}",
                    f"--default-background-color={fondo}", f"--window-size={w},{h}", f"--screenshot={png}", pagina.as_uri()],
                   check=True, capture_output=True, timeout=60)
    return Image.open(png).convert("RGBA")


def guardar(im, nombre):
    im = im.crop(im.getbbox())
    im = im.resize((round(im.width * ALTO / im.height), ALTO), Image.LANCZOS)
    im.save(UI / "personajes" / f"{nombre}.webp", quality=88, method=6)
    print(nombre, im.size)


def dibujos():
    (UI / "personajes").mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as d:
        for f in sorted((Path(__file__).parent / "dibujos").glob("*.svg")):
            svg = f.read_text(encoding="utf-8")
            w, h = (int(re.search(rf'<svg[^>]* {k}="(\d+)"', svg).group(1)) for k in ("width", "height"))
            guardar(foto(Path(d), f.stem, svg, w, h), f.stem)


def tema(ruta):
    pre, post, personajes = escena(ruta)
    pre = quieto(pre)
    # La luna pasa de la esquina (taparía el reloj) a detrás del personaje, más tenue.
    pre, n = re.subn(r'<circle class="moon"[^>]*/>', "", pre)
    assert n == 1, "cambió el dibujo del cielo"
    post = '<circle cx="672" cy="230" r="200" fill="url(#mo)" opacity=".42"/>' + post
    oscuro, claro = (pre.replace("(prefers-color-scheme: dark)", x) for x in ("all", "not all"))
    estilo = re.search(r"<style>.*?</style>", oscuro, re.S).group(0)

    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as d, ThreadPoolExecutor(4) as grupo:
        d = Path(d)
        # El cielo se dibuja más grande y se achica: así las ramas quedan a escala de una pantalla de 7 pulgadas.
        cielos = [(n, luz, tinte, grupo.submit(foto, d, n, f'<div style="width:1536px;height:900px">{c}{post}</div>', 1536, 900, fondo))
                  for n, c, fondo, luz, tinte in (("fondo", oscuro, "010204ff", 0.9, (13, 16, 26)), ("fondo-claro", claro, "f7f9fcff", 0.5, (126, 127, 129)))]
        figuras = {}
        for n, g in personajes.items():
            w, h = g["w"] + 80, g["h"] + 80
            svg = f'<svg xmlns="http://www.w3.org/2000/svg" class="r" width="{w}" height="{h}" viewBox="-40 -40 {w} {h}">{estilo}{g["body"]}</svg>'
            figuras[n] = grupo.submit(foto, d, n, svg, w, h)
        for n, luz, tinte, cielo in cielos:
            base = cielo.result().convert("RGB").resize((W, H), Image.LANCZOS)
            base.save(UI / f"{n}.jpg", quality=90, optimize=True)
            vidrio = np.asarray(base.filter(ImageFilter.GaussianBlur(22)), np.float32) * luz + np.array(tinte, np.float32)
            vidrio += np.random.default_rng(3).normal(0, 1.1, vidrio.shape[:2])[..., None]
            Image.fromarray(np.clip(vidrio, 0, 255).astype(np.uint8)).save(UI / f"{n}-vidrio.jpg", quality=88, optimize=True)
        for n, f in figuras.items():
            guardar(f.result(), n)



def icono():
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as d:
        im = foto(Path(d), "icono", (Path(__file__).parent / "icono.svg").read_text(encoding="utf-8"), 256, 256)
    im.save(UI / "icono.png", optimize=True)
    im.save(Path(__file__).parent / "icono.ico", sizes=[(n, n) for n in (16, 20, 24, 32, 48, 64, 256)])


icono()
dibujos()
rutas = [Path(sys.argv[1])] if len(sys.argv) > 1 else sorted(TEMAS.glob("*/hooks/scene.ts"), key=lambda p: p.stat().st_mtime)
if rutas:
    tema(rutas[-1])
