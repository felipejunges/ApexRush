"""walls.py barriers.json ways.json traced.json points.txt scale pit_side pit_from pit_to
-> prints WallSections for TrackDefinition from the real barriers in OpenStreetMap (run from tools/tracks/osm).
barriers.json: Overpass 'way["barrier"](box);out tags geom;'. ways.json / traced.json: what the track was traced from.
points.txt: the finished track in the game, one line per sample, "s x y nx ny" (Track.SignedS, Points, Normals), written by a one-off
block in a copy of Simulation.cs. pit_side, pit_from, pit_to: left out there (the pit wall and the pit road)."""
import json, math, sys
barriers, ways, traced, points = sys.argv[1:5]; scale = float(sys.argv[5]); pit_side = int(sys.argv[6]); pit_from, pit_to = map(float, sys.argv[7:9])
HALF = 5.2 * scale       # half the width of the real track: the wall keeps its real distance from the edge
MINM, MAXM = 2.5, 9      # nearest wall (as in Monaco); further away than this there is none (set a wide run-off by hand, as at the Canada hairpin)
KINDS = ('jersey_barrier', 'guard_rail', 'wall', 'retaining_wall', 'fence', 'yes')
W = [e for e in json.load(open(ways))['elements'] if e['type'] == 'way']
lat0 = sum(g['lat'] for w in W for g in w['geometry']) / sum(len(w['geometry']) for w in W); c = math.cos(math.radians(lat0))
pr = lambda g: (g['lon'] * 111320 * c * scale, -g['lat'] * 110540 * scale)
T = sorted(tuple(map(float, l.split())) for l in open(points)); N = len(T); st = T[1][0] - T[0][0]; L = N * st
# the shift from the map to the game: fit the traced lap onto the track
loop = [(x * scale, y * scale) for x, y in json.load(open(traced))['loop']]; fine = []
for a, b in zip(loop, loop[1:] + loop[:1]):
    m = max(1, int(math.dist(a, b) / 3)); fine += [(a[0] + (b[0] - a[0]) * k / m, a[1] + (b[1] - a[1]) * k / m) for k in range(m)]
mid = lambda Q, k: (min(q[k] for q in Q) + max(q[k] for q in Q)) / 2
G = [t[1:3] for t in T[::12]]; tx, ty = mid(G, 0) - mid(fine, 0), mid(G, 1) - mid(fine, 1)
for _ in range(40):
    near = [(g, min(fine, key=lambda q: (q[0] + tx - g[0]) ** 2 + (q[1] + ty - g[1]) ** 2)) for g in G]
    tx, ty = sum(g[0] - q[0] for g, q in near) / len(G), sum(g[1] - q[1] for g, q in near) / len(G)
segs = []
for e in json.load(open(barriers))['elements']:
    if e.get('tags', {}).get('barrier') in KINDS:
        p = [(x + tx, y + ty) for x, y in map(pr, e['geometry'])]; segs += list(zip(p, p[1:]))
def cast(px, py, dx, dy, best):
    hit = None
    for a, q in segs:
        ex, ey = q[0] - a[0], q[1] - a[1]; den = dx * ey - dy * ex
        if abs(den) < 1e-9: continue
        t = ((a[0] - px) * ey - (a[1] - py) * ex) / den; u = ((a[0] - px) * dy - (a[1] - py) * dx) / den
        if 0 <= u <= 1 and 0 < t < best: best = hit = t
    return hit
def rad(i, h=4):
    a, b, q = [T[(i + k) % N][1:3] for k in (-h, 0, h)]; cr = (b[0] - a[0]) * (q[1] - a[1]) - (b[1] - a[1]) * (q[0] - a[0])
    return (math.dist(a, b) * math.dist(b, q) * math.dist(q, a) / (2 * abs(cr)), 1 if cr > 0 else -1) if abs(cr) > 1e-6 else (1e9, 1)
def runs_of(ok):
    z = next((i for i in range(N) if not ok(i - 1) and ok(i)), None); out = []; i = z
    while z is not None and i < z + N:
        a = i
        while i < z + N and ok(i % N): i += 1
        if i > a: out.append((a, i))
        else: i += 1
    return out
def simplify(p):
    if len(p) < 3: return p
    (x0, y0), (x1, y1) = p[0], p[-1]
    e, j = max((abs(q[1] - (y0 + (y1 - y0) * (q[0] - x0) / (x1 - x0))), j) for j, q in enumerate(p[1:-1], 1))
    return [p[0], p[-1]] if e < .8 else simplify(p[:j + 1])[:-1] + simplify(p[j:])
runs = []; short = int(24 / st)
fits = lambda i, side, margin: not (rad(i)[1] == side and 7.5 + margin > .8 * rad(i)[0])  # on the inside of a tight corner it would fold over
for side in (-1, 1):
    m = []
    for i, (s, x, y, nx, ny) in enumerate(T):
        t = None if side == pit_side and pit_from < s < pit_to else cast(x, y, side * nx, side * ny, HALF + MAXM)
        v = None if t is None else max(MINM, t - HALF); m.append(v if v is not None and fits(i, side, v) else None)
    for a, b in runs_of(lambda i: m[i] is None):        # close short gaps...
        if b - a <= short:
            v0, v1 = m[(a - 1) % N], m[b % N]
            for k in range(a, b): m[k % N] = v0 + (v1 - v0) * (k - a + 1) / (b - a + 1)
    for a, b in runs_of(lambda i: m[i] is not None):    # ...and drop short pieces
        if b - a < short: continue
        v = [m[k % N] for k in range(a, b)]; med = lambda w: sorted(w)[len(w) // 2]
        runs.append((side, [(T[a % N][0] + k * st, y) for k, y in simplify([(k, med(v[max(0, k - 4):k + 5])) for k in range(len(v))])]))
for side, q in runs:    # after an open stretch a wall angles in, so that a car on the grass slides along it
    s0, m0 = q[0]
    if min(d for d in ((s0 - o[-1][0]) % L for sd, o in runs if sd == side) if d > 0) < 40: continue
    at = lambda s: min(range(N), key=lambda i: abs((T[i][0] - s + L / 2) % L - L / 2))
    for ln in (24, 18, 12):
        if all(fits(at(s0 - k), side, m0 + ln / 3 * k / ln) for k in range(0, ln + 1, 2)): q.insert(0, (s0 - ln, m0 + ln / 3)); break
print(',\n'.join('(%d, [%s])' % (sd, ', '.join('(%d, %s)' % (round(s), ('%.1f' % y).rstrip('0').rstrip('.')) for s, y in q)) for sd, q in runs))
