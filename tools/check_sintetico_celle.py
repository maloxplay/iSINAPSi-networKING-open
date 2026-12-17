#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-only
"""alpha16.10: verifica che nel «Risultato test sintetico» nessun testo esca dalla propria cella.
Ricava i bordi delle celle dalle linee della tabella nel PDF (PyMuPDF) e confronta i riquadri delle parole.
Uso: check_sintetico_celle.py file.pdf [...]   → stampa OK/FUORI per file, codice di uscita 1 se qualcosa esce."""
import sys, pymupdf

def check(path, tol=0.4):
    doc = pymupdf.open(path)
    problems, cells_total, words_total = [], 0, 0
    for pno, page in enumerate(doc, 1):
        segs = []
        for dr in page.get_drawings():
            for it in dr["items"]:
                if it[0] == "l":
                    a, b = it[1], it[2]
                    if abs(a.y - b.y) < 0.3 and abs(a.x - b.x) > 5:
                        segs.append((a.y, min(a.x, b.x), max(a.x, b.x)))
                elif it[0] == "re" and it[1].height < 2 and it[1].width > 5:
                    r = it[1]; segs.append((r.y0, r.x0, r.x1))
        if not segs:
            continue
        # linee orizzontali della tabella: raggruppa i segmenti per y
        lines = {}
        for y, x0, x1 in segs:
            k = next((k for k in lines if abs(k - y) < 0.6), y)
            lines.setdefault(k, []).append((x0, x1))
        ys = sorted(lines)
        # la tabella finisce dove i segmenti non coprono più tutta la larghezza (sotto ci sono note e firma, e la linea del piè di pagina)
        full = max(max(x1 for _, x1 in lines[k]) - min(x0 for x0, _ in lines[k]) for k in ys)
        ys = [k for k in ys if max(x1 for _, x1 in lines[k]) - min(x0 for x0, _ in lines[k]) > full * 0.9]
        if len(ys) >= 3 and ys[-1] > page.rect.height - 60 and ys[-1] - ys[-2] > 45: ys.pop()   # fascia sotto la tabella (note, firma) fino al piè di pagina
        if len(ys) > 3:
            gaps = sorted(ys[i + 1] - ys[i] for i in range(len(ys) - 1))
            med = gaps[len(gaps) // 2]
            while len(ys) > 2 and ys[-1] - ys[-2] > 2.5 * med: ys.pop()
        # con la griglia le linee verticali finiscono sul bordo inferiore della tabella: le linee orizzontali sotto (piè di pagina) non fanno parte della tabella
        vb = 0
        for dr in page.get_drawings():
            r = dr["rect"]
            if r.width < 1 and r.height > 3: vb = max(vb, r.y1)
        if vb > 0:
            ys = [k for k in ys if k <= vb + 1.0]
        if len(ys) < 2:
            continue
        # bordi verticali = estremi dei segmenti della prima linea (intestazione)
        xs = sorted({round(x, 1) for seg in lines[ys[0]] for x in seg})
        merged = []
        for x in xs:
            if not merged or x - merged[-1] > 1.0: merged.append(x)
        xs = merged
        # con la griglia ci sono anche linee verticali: i bordi delle colonne si prendono da quelle (più precisi), se coprono la tabella
        vsegs = []
        for dr in page.get_drawings():
            for it in dr["items"]:
                if it[0] == "l":
                    a, b = it[1], it[2]
                    if abs(a.x - b.x) < 0.3 and abs(a.y - b.y) > 3:
                        vsegs.append((a.x, min(a.y, b.y), max(a.y, b.y)))
                elif it[0] == "re" and it[1].width < 2 and it[1].height > 3:
                    r = it[1]; vsegs.append((r.x0, r.y0, r.y1))
        if vsegs and len(ys) >= 2:
            vx = sorted(x for x, y0, y1 in vsegs if y1 > ys[0] - 1 and y0 < ys[-1] + 1)
            vm = []
            for x in vx:
                if not vm or x - vm[-1] > 1.0: vm.append(round(x, 1))
            if len(vm) >= 3 and abs(vm[0] - xs[0]) < 2 and abs(vm[-1] - xs[-1]) < 2:
                xs = vm
        words = [w for w in page.get_text("words")]
        for wi in range(len(ys) - 1):
            top, bot = ys[wi], ys[wi + 1]
            for ci in range(len(xs) - 1):
                L, R = xs[ci], xs[ci + 1]
                cells_total += 1
                for w in words:
                    cx, cy = (w[0] + w[2]) / 2, (w[1] + w[3]) / 2
                    if not (L <= cx <= R and top <= cy <= bot):
                        continue
                    words_total += 1
                    if w[0] < L - tol or w[2] > R + tol or w[1] < top - tol or w[3] > bot + tol:
                        problems.append(f"pag {pno} cella riga {wi} col {ci}: «{w[4]}» fuori ({w[0]:.1f},{w[1]:.1f},{w[2]:.1f},{w[3]:.1f}) cella ({L:.1f},{top:.1f},{R:.1f},{bot:.1f})")
        # parole dentro la fascia della tabella ma non assegnate ad alcuna cella = fuori dalle celle
        for w in words:
            cy = (w[1] + w[3]) / 2
            if ys[0] <= cy <= ys[-1]:
                cx = (w[0] + w[2]) / 2
                if not any(xs[c] <= cx <= xs[c + 1] for c in range(len(xs) - 1)):
                    problems.append(f"pag {pno}: «{w[4]}» fuori dalla tabella")
    return problems, cells_total, words_total

if __name__ == "__main__":
    bad = False
    for f in sys.argv[1:]:
        pr, c, n = check(f)
        print(f"{'OK' if not pr else 'FUORI'} {f}: {c} celle, {n} parole controllate, {len(pr)} fuori cella")
        for x in pr[:15]: print("   ", x)
        bad |= bool(pr)
    sys.exit(1 if bad else 0)
