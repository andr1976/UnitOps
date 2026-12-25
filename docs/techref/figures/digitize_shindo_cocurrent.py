"""Digitize the measured points of Figs. 3 and 4 of Shindo et al., J. Chem. Eng. Japan 18(6) (1985) 485-489
(He/O2/Ar through microporous glass, co-current flow, 407 K). The paper is free on J-STAGE,
doi 10.1252/jcej.18.485; it is not distributed in the repo.

The scan is 1-bit. Axes are calibrated on the printed gridlines (pixel rows/columns of the long lines).
Open markers enclose white pixels: centre = bounding-box centre of the small enclosed white regions, halves
split by a curve being merged. Filled markers: morphological opening. Overlays are written for checking.

Usage: python digitize_shindo_cocurrent.py <paper.pdf> <overlay-dir>"""
import sys, os
import numpy as np, fitz
from scipy import ndimage as nd
from PIL import Image, ImageDraw
pdf, out = sys.argv[1], sys.argv[2]
pg = fitz.open(pdf)[2]; Z = 600/72; R = pg.rect
FIG = {
 "fig3": dict(clip=(0.13, 0.05, 0.47, 0.46), x=([287, 855.5, 1425.5], [20, 40, 60]),
              up=([137, 512.5, 888.5, 1270.5, 1642.5], [.6, .5, .4, .3, .2]), lo=([2018.5, 2397.5], [.3, .2]), split=1775, box=(660, 200, 1500, 490)),
 "fig4": dict(clip=(0.55, 0.05, 0.93, 0.46), x=([637.5, 1203.5], [40, 60]),
              up=([682.5, 1056.5, 1434.5], [.5, .4, .3]), lo=([1995, 2380], [.3, .2]), split=1690, box=(690, 190, 1560, 480)),
}
def lin(px, v):
    k = np.polyfit(px, v, 1); return lambda p: k[0]*p + k[1]
def merge(pts, d):
    pts = [list(p) for p in pts]; done = []
    while pts:
        g = [pts.pop()]; grew = True
        while grew:
            grew = False
            for q in list(pts):
                if any(np.hypot((q[0]+q[2]-r[0]-r[2])/2, (q[1]+q[3]-r[1]-r[3])/2) < d for r in g):
                    g.append(q); pts.remove(q); grew = True
        g = np.array(g); done.append((g[:, 0].min(), g[:, 1].min(), g[:, 2].max(), g[:, 3].max()))
    return done
for name, f in FIG.items():
    c = f["clip"]; clip = fitz.Rect(R.width*c[0], R.height*c[1], R.width*c[2], R.height*c[3])
    pm = pg.get_pixmap(matrix=fitz.Matrix(Z, Z), clip=clip, colorspace=fitz.csGRAY)
    im = np.frombuffer(pm.samples, np.uint8).reshape(pm.height, pm.stride)[:, :pm.width]; ink = im < 128
    X, U, L = lin(*f["x"]), lin(*f["up"]), lin(*f["lo"])
    lab, n = nd.label(~ink); boxes = []
    for i, s in enumerate(nd.find_objects(lab)):
        h, w = s[0].stop-s[0].start, s[1].stop-s[1].start; a = (lab[s] == i+1).sum()
        if 30 < a < 1600 and h < 45 and w < 45: boxes.append((s[1].start, s[0].start, s[1].stop, s[0].stop))
    op = [b for b in merge(boxes, 24) if 14 < b[2]-b[0] < 60 and 14 < b[3]-b[1] < 60]
    core = nd.binary_opening(ink, np.ones((13, 13))); lab, n = nd.label(core); fl = []
    for s in nd.find_objects(lab): fl.append((s[1].start, s[0].start, s[1].stop, s[0].stop))
    fl = [b for b in fl if b[1] > f["split"]]
    img = Image.fromarray(im).convert("RGB"); d = ImageDraw.Draw(img); rows = []
    for kind, bs, col in (("open", op, "red"), ("filled", fl, "blue")):
        for b in bs:
            cx, cy = (b[0]+b[2])/2, (b[1]+b[3])/2; bx = f["box"]
            if bx[0] < cx < bx[2] and bx[1] < cy < bx[3]: continue
            v = (L if cy > f["split"] else U)(cy)
            if not (0.15 < v < 0.62): continue
            rows.append((round(float(X(cx)), 1), kind, round(float(v), 3))); d.ellipse((cx-28, cy-28, cx+28, cy+28), outline=col, width=4); d.point((cx, cy), fill=col)
    img.save(os.path.join(out, name+"_overlay.png"))
    print(name); [print("  ", r) for r in sorted(rows)]
