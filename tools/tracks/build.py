"""build.py traced.json ways.json pit_regex scale min_game_radius out_prefix
-> out_prefix.cps.json (control points, CP0->CP1 = main straight), out_prefix.png"""
import json, math, sys, re
src, ways_f, pit_re, scale, rgame, outp = sys.argv[1], sys.argv[2], sys.argv[3], float(sys.argv[4]), float(sys.argv[5]), sys.argv[6]
loop = json.load(open(src))['loop']
SPREAD = float(sys.argv[7]) if len(sys.argv) > 7 else 3.0

def resample(pts, step=2.0):
    cum = [0.0]
    for i in range(1, len(pts)): cum.append(cum[-1] + math.dist(pts[i - 1], pts[i]))
    L = cum[-1] + math.dist(pts[-1], pts[0]); n = int(L / step); out = []; j = 0
    ext = pts + [pts[0]]; cume = cum + [L]
    for k in range(n):
        s = k * L / n
        while cume[j + 1] < s: j += 1
        seg = cume[j + 1] - cume[j]; t = (s - cume[j]) / seg if seg else 0
        out.append([ext[j][0] + (ext[j + 1][0] - ext[j][0]) * t, ext[j][1] + (ext[j + 1][1] - ext[j][1]) * t])
    return out

P = resample(loop); n = len(P)
def rad(Q, k, h=4):
    a, b, c = Q[k - h], Q[k], Q[(k + h) % len(Q)]
    ab, bc, ca = math.dist(a, b), math.dist(b, c), math.dist(c, a)
    cr = abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]))
    return ab * bc * ca / (2 * cr) if cr > 1e-9 else 1e9
# 1. smooth corners tighter than rgame (in game metres)
rmin = rgame / scale; it = 0
while rgame > 0 and it < 6000:
    tight = [k for k in range(n) if rad(P, k) < rmin]
    if not tight: break
    w = [0.0] * n
    for k in tight:
        for dd in range(-12, 13): w[(k + dd) % n] = max(w[(k + dd) % n], 1 - abs(dd) / 13)
    Q = [p[:] for p in P]
    for k in range(n):
        if w[k]:
            a, b = P[k - 1], P[(k + 1) % n]; wk = 0.5 * w[k]
            Q[k] = [P[k][0] + wk * ((a[0] + b[0]) / 2 - P[k][0]), P[k][1] + wk * ((a[1] + b[1]) / 2 - P[k][1])]
    P = Q; it += 1
    if it % 20 == 0: P = resample(P); n = len(P)
P = resample(P); n = len(P)
print(f"smoothing: {it} iterations, tightest now {min(rad(P, k) for k in range(n)) * scale:.1f} m in game")
# 2. pit lane points
d = json.load(open(ways_f)); allw = [e for e in d['elements'] if e['type'] == 'way']
lat0 = sum(g['lat'] for w in allw for g in w['geometry']) / sum(len(w['geometry']) for w in allw)
c = math.cos(math.radians(lat0)); pr = lambda g: (g['lon'] * 111320 * c, -g['lat'] * 110540)
pit = [pr(g) for w in allw if pit_re and re.search(pit_re, w.get('tags', {}).get('name') or '') for g in w['geometry']]
# densify pit
dense = []
for w in allw:
    if not (pit_re and re.search(pit_re, w.get('tags', {}).get('name') or '')): continue
    g = [pr(x) for x in w['geometry']]
    for i in range(len(g) - 1):
        m = max(1, int(math.dist(g[i], g[i + 1]) / 5))
        dense += [(g[i][0] + (g[i + 1][0] - g[i][0]) * t / m, g[i][1] + (g[i + 1][1] - g[i][1]) * t / m) for t in range(m)]
near = [bool(dense) and min(math.dist(P[k], q) for q in dense) < 90 for k in range(n)] if dense else [True] * n
# 3. longest straight (heading spread <= 3 deg) among points beside the pit lane
head = [math.atan2(P[(k + 3) % n][1] - P[k - 3][1], P[(k + 3) % n][0] - P[k - 3][0]) for k in range(n)]
best = (0, 0, 0)
for a in range(n):
    if not near[a]: continue
    h0 = head[a]; lo = hi = 0.0; b = a
    while True:
        nb = (b + 1) % n
        if nb == a or not near[nb]: break
        dh = (head[nb] - h0 + math.pi) % (2 * math.pi) - math.pi
        lo, hi = min(lo, dh), max(hi, dh)
        if hi - lo > math.radians(SPREAD): break
        b = nb
    ln = ((b - a) % n) * 2.0
    if ln > best[0]: best = (ln, a, b)
ln, a, b = best
# shave 4 m each end so CP1 is not inside the next corner's entry
a = (a + 2) % n; b = (b - 2) % n
print(f"main straight {ln * scale:.0f} m in game (real {ln:.0f} m) at s={a * 2}..{b * 2}")
# pit side relative to the straight
if dense:
    tx, ty = P[b][0] - P[a][0], P[b][1] - P[a][1]
    mid = [(P[a][0] + P[b][0]) / 2, (P[a][1] + P[b][1]) / 2]
    q = min(dense, key=lambda q: math.dist(q, mid))
    print("pit side on the straight:", "RIGHT (+1)" if (q[0] - mid[0]) * -ty + (q[1] - mid[1]) * tx > 0 else "LEFT (-1)")
# 4. control points: CP0 = a, CP1 = b, then the rest; finer where it bends
order = [P[(b + k) % n] for k in range(((a - b) % n) + 1)]  # from b around to a
def bend_at(i):
    h1 = math.atan2(order[i][1] - order[i - 3][1], order[i][0] - order[i - 3][0]) if i >= 3 else None
    h2 = math.atan2(order[min(i + 3, len(order) - 1)][1] - order[i][1], order[min(i + 3, len(order) - 1)][0] - order[i][0])
    return 0 if h1 is None else abs((h2 - h1 + math.pi) % (2 * math.pi) - math.pi)
cps = [P[a], P[b]]; acc = 0.0
for i in range(1, len(order) - 1):
    acc += 2.0
    bd = bend_at(i); step = (10 / scale) if bd > 0.12 else (22 / scale) if bd > 0.02 else (60 / scale)
    if acc >= step and math.dist(order[i], P[a]) > 12 / scale:
        cps.append(order[i]); acc = 0.0
ox, oy = P[a]
cps = [[round((x - ox) * scale), round((y - oy) * scale)] for x, y in cps]
# drop duplicates
out = []
for p in cps:
    if not out or math.dist(p, out[-1]) >= 3: out.append(p)
print(f"lap {n * 2 * scale:.0f} m in game, {len(out)} CPs")
json.dump(out, open(outp + '.cps.json', 'w'))
try:
    from PIL import Image, ImageDraw
    xs = [p[0] for p in out]; ys = [p[1] for p in out]; S = 560; pad = 30
    sc = (S - 2 * pad) / max(max(xs) - min(xs), max(ys) - min(ys))
    img = Image.new('RGB', (S, S), (40, 90, 45)); dr = ImageDraw.Draw(img)
    T = lambda p: ((p[0] - min(xs)) * sc + pad, (p[1] - min(ys)) * sc + pad)
    dr.line([T(p) for p in out] + [T(out[0])], fill=(225, 225, 225), width=5, joint='curve')
    dr.line([T(out[0]), T(out[1])], fill=(255, 210, 0), width=5)
    dr.text((8, 8), outp.split('/')[-1], fill=(255, 255, 255))
    img.save(outp + '.png')
except ImportError: pass
