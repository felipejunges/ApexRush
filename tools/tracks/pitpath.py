"""pitpath.py real.json points.txt pit_side half_width from to min_radius clearance spacing [end_lateral [real_from real_to]]
-> the Via points of a PitShortcut (TrackDefinition): the real pit road, smoothed until every bend has at least min_radius while its middle
stays at least clearance m from the middle of the track. real.json: the pit road in game coordinates [[x, y], ...]. points.txt: see walls.py.
from / to: lap distances where it leaves and meets the lane beside the track (9 m beyond the edge). When "to" lies in the exit, where the
lane already comes back to the track, give its lateral there (Track.PitRoadLateral) as end_lateral. real_from / real_to: the part of the real
road to follow (default: all but 12 m at each end)."""
import json, math, sys
real = json.load(open(sys.argv[1])); T = sorted(tuple(map(float, l.split())) for l in open(sys.argv[2]))
side = int(sys.argv[3]); half, a, b, rmin, clear, spacing = map(float, sys.argv[4:10]); N = len(T)
near = lambda z: min(T, key=lambda t: (t[1] - z[0]) ** 2 + (t[2] - z[1]) ** 2)
end = float(sys.argv[10]) if len(sys.argv) > 10 else half + 9
r0, r1 = map(float, sys.argv[11:13]) if len(sys.argv) > 12 else (a + 12, b - 12)
def lane(s): t = min(T, key=lambda t: abs(t[0] - s)); o = side * (end if s > (a + b) / 2 else half + 9); return (t[1] + o * t[3], t[2] + o * t[4])
def resample(p, d):
    cum = [0.0]
    for q, r in zip(p, p[1:]): cum.append(cum[-1] + math.dist(q, r))
    n = max(2, round(cum[-1] / d)); out = []; j = 0
    for k in range(n + 1):
        s = cum[-1] * k / n
        while j < len(p) - 2 and cum[j + 1] < s: j += 1
        f = (s - cum[j]) / max(1e-9, cum[j + 1] - cum[j]); out.append((p[j][0] + (p[j + 1][0] - p[j][0]) * f, p[j][1] + (p[j + 1][1] - p[j][1]) * f))
    return out
def radius(p, k, h=2):
    x, y, z = p[k - h], p[k], p[k + h]; cr = abs((y[0] - x[0]) * (z[1] - x[1]) - (y[1] - x[1]) * (z[0] - x[0]))
    return math.dist(x, y) * math.dist(y, z) * math.dist(z, x) / (2 * cr) if cr > 1e-9 else 1e9
inner = [z for z in resample(real, 2) if r0 < near(z)[0] < r1 and math.dist(z, near(z)[1:3]) < 60]
p = resample([lane(a - 6), lane(a - 3), lane(a)] + inner + [lane(b), lane(b + 3), lane(b + 6)], 2)
near_track = [t for t in T if a - 120 < t[0] < b + 120]
for it in range(3000):
    fixed = 3; q = p[:]
    tight = [k for k in range(fixed, len(p) - fixed) if radius(p, k) < rmin * 1.05]
    w = [0.0] * len(p)
    for k in tight:
        for d in range(-8, 9):
            if fixed <= k + d < len(p) - fixed: w[k + d] = max(w[k + d], 1 - abs(d) / 9)
    for k in range(fixed, len(p) - fixed):
        g = max(w[k], .05) * .5
        q[k] = (p[k][0] + g * ((p[k - 1][0] + p[k + 1][0]) / 2 - p[k][0]), p[k][1] + g * ((p[k - 1][1] + p[k + 1][1]) / 2 - p[k][1]))
        t = min(near_track, key=lambda t: (t[1] - q[k][0]) ** 2 + (t[2] - q[k][1]) ** 2); d = math.dist(q[k], t[1:3])
        if d < clear: q[k] = (t[1] + (q[k][0] - t[1]) * clear / d, t[2] + (q[k][1] - t[2]) * clear / d)
    p = q
    if not tight and it > 60: break
    if it % 25 == 0: p = p[:3] + resample(p[3:-3], 2) + p[-3:]
mid = p[3:-3]; via = resample(mid, spacing)[1:-1]
print('steps', it, 'tightest %.1f m' % min(radius(p, k) for k in range(2, len(p) - 2)), 'closest %.1f m' % min(math.dist(z, near(z)[1:3]) for z in mid), file=sys.stderr)
print('[' + ', '.join('(%d, %d)' % (round(x), round(y)) for x, y in via) + ']')
