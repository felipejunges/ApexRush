"""pitways.py traced.json ways.json : per pit-named way, which side of the traced lap it runs on and where."""
import json, math, sys, re
t = json.load(open(sys.argv[1])); P = t['loop']; n = len(P)
cum = [0.0]
for i in range(1, n): cum.append(cum[-1] + math.dist(P[i - 1], P[i]))
d = json.load(open(sys.argv[2]))
allw = [e for e in d['elements'] if e['type'] == 'way']
lat0 = sum(g['lat'] for w in allw for g in w['geometry']) / sum(len(w['geometry']) for w in allw)
c = math.cos(math.radians(lat0)); pr = lambda g: (g['lon'] * 111320 * c, -g['lat'] * 110540)
for w in allw:
    nm = w.get('tags', {}).get('name') or ''
    if not re.search(r'pit|stand|box', nm, re.I): continue
    pts = [pr(g) for g in w['geometry']]
    votes = []; ss = []
    for q in pts[len(pts) // 4: 3 * len(pts) // 4 + 1]:
        i = min(range(n), key=lambda k: math.dist(P[k], q))
        tx, ty = P[(i + 1) % n][0] - P[i - 1][0], P[(i + 1) % n][1] - P[i - 1][1]
        votes.append(1 if (q[0] - P[i][0]) * -ty + (q[1] - P[i][1]) * tx > 0 else -1); ss.append((cum[i], math.dist(P[i], q)))
    L = sum(math.dist(pts[k], pts[k + 1]) for k in range(len(pts) - 1))
    print(f"  {nm[:40]:40s} len {L:5.0f}  side {'RIGHT' if sum(votes) > 0 else 'LEFT '} ({max(votes.count(1), votes.count(-1))}/{len(votes)})  s {min(s for s, _ in ss):5.0f}..{max(s for s, _ in ss):5.0f}  dist {min(x for _, x in ss):3.0f}-{max(x for _, x in ss):3.0f} m")
