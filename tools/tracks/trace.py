"""trace.py: OSM circuit -> loop polyline (metres, x east, y south = screen) in racing direction + pit lane.
usage: trace.py rel <rel.json> <out.json> [reverse]
       trace.py graph <ways.json> <out.json> <target_len_m> <exclude_regex> [include_regex] [reverse]
"""
import json, math, re, sys, itertools

def proj_factory(lat0):
    c = math.cos(math.radians(lat0))
    return lambda g: (g['lon'] * 111320 * c, -g['lat'] * 110540)

def length(p): return sum(math.dist(p[i], p[i + 1]) for i in range(len(p) - 1))

def chain_ordered(polys):
    """Join ordered polylines, flipping each so endpoints connect."""
    out = list(polys[0])
    # orient first using second
    if len(polys) > 1:
        a, b = polys[0], polys[1]
        ends = min((math.dist(a[-1], b[0]), 0), (math.dist(a[-1], b[-1]), 0), (math.dist(a[0], b[0]), 1), (math.dist(a[0], b[-1]), 1))
        if ends[1] == 1: out = out[::-1]
    gaps = []
    for p in polys[1:]:
        if math.dist(out[-1], p[0]) <= math.dist(out[-1], p[-1]): q = p
        else: q = p[::-1]
        gaps.append(math.dist(out[-1], q[0]))
        out.extend(q[1:] if gaps[-1] < 0.5 else q)
    return out, gaps

SNAP = next((float(x[5:]) for x in sys.argv if x.startswith('snap=')), 0)
sys.argv = [x for x in sys.argv if not x.startswith('snap=')]
mode, src, dst = sys.argv[1], sys.argv[2], sys.argv[3]
d = json.load(open(src))
if mode == 'rel':
    rel = d['elements'][0]
    ways = [m for m in rel['members'] if m['type'] == 'way' and m.get('role') not in ('pit_lane',) and 'geometry' in m]
    pits = [m for m in rel['members'] if m['type'] == 'way' and m.get('role') == 'pit_lane']
    lat0 = sum(g['lat'] for m in ways for g in m['geometry']) / sum(len(m['geometry']) for m in ways)
    P = proj_factory(lat0)
    polys = [[P(g) for g in m['geometry']] for m in ways]
    loop, gaps = chain_ordered(polys)
    print(f"relation: {len(ways)} ways, closing gap {math.dist(loop[0], loop[-1]):.1f} m, worst joint gap {max(gaps):.1f} m")
    pit = [P(g) for m in pits for g in m['geometry']]
    rev = 'reverse' in sys.argv[4:]
else:
    target, excl = float(sys.argv[4]), re.compile(sys.argv[5], re.I)
    incl = re.compile(sys.argv[6], re.I) if len(sys.argv) > 6 and sys.argv[6] not in ('', 'reverse') else None
    rev = 'reverse' in sys.argv[6:]
    allw = [e for e in d['elements'] if e['type'] == 'way']
    lat0 = sum(g['lat'] for w in allw for g in w['geometry']) / sum(len(w['geometry']) for w in allw)
    P = proj_factory(lat0)
    key = lambda g: (round(g['lat'], 7), round(g['lon'], 7))
    pitw = [w for w in allw if re.search(r'pit|stand|box', w.get('tags', {}).get('name', '') or '', re.I)]
    pit = [P(g) for w in pitw for g in w['geometry']]
    ways = [w for w in allw if not excl.search(w.get('tags', {}).get('name', '') or '') and (incl is None or incl.search(w.get('tags', {}).get('name', '') or ''))]
    # optional: snap loose ends to the nearest point of another way (mapping gaps)
    snap = SNAP
    if snap:
        from collections import Counter as _C
        cnt = _C(key(g) for w in ways for g in w['geometry'])
        for wi, w in enumerate(ways):
            for end in (0, -1):
                g = w['geometry'][end]
                if cnt[key(g)] > 1: continue
                cand = min(((math.dist(P(g), P(h)), h) for wj, v in enumerate(ways) if wj != wi for h in v['geometry']), key=lambda t: t[0])
                if cand[0] <= snap:
                    if end == 0: w['geometry'].insert(0, cand[1])
                    else: w['geometry'].append(cand[1])
                    print(f"  snapped a loose end of {w.get('tags', {}).get('name')} by {cand[0]:.1f} m")
    # split ways at points shared with other ways (junctions in the middle of a way)
    from collections import Counter
    seen = Counter()
    for w in ways:
        for k in {key(g) for g in w['geometry']}: seen[k] += 1
    split = []
    for w in ways:
        g = w['geometry']; cur = [g[0]]
        for j in range(1, len(g)):
            cur.append(g[j])
            if j < len(g) - 1 and seen[key(g[j])] > 1:
                split.append({'geometry': cur, 'tags': dict(w.get('tags', {}), name=(w.get('tags', {}).get('name') or 'w') + f'#{len(split)}')}); cur = [g[j]]
        split.append({'geometry': cur, 'tags': dict(w.get('tags', {}), name=(w.get('tags', {}).get('name') or 'w') + f'#{len(split)}')})
    ways = split
    edges = []  # (from, to, pts, len, name)
    for w in ways:
        g = w['geometry']; pts = [P(x) for x in g]; L = length(pts); ow = w.get('tags', {}).get('oneway'); nm = w.get('tags', {}).get('name')
        if ow == '-1': edges.append((key(g[-1]), key(g[0]), pts[::-1], L, nm))
        elif ow == 'yes': edges.append((key(g[0]), key(g[-1]), pts, L, nm))
        else:
            edges.append((key(g[0]), key(g[-1]), pts, L, nm)); edges.append((key(g[-1]), key(g[0]), pts[::-1], L, nm))
    out = {}
    for i, e in enumerate(edges): out.setdefault(e[0], []).append(i)
    best = [1e18, None]
    import sys as _s; _s.setrecursionlimit(10000)
    count = [0]
    def dfs(start, node, used_nodes, used_ways, L, path):
        count[0] += 1
        if count[0] > 3_000_000: return
        for i in out.get(node, []):
            e = edges[i]; wid = id(e[2]) if False else e[4], round(e[3], 1)
            if wid in used_ways: continue
            nL = L + e[3]
            if nL > target * 1.25: continue
            if e[1] == start:
                if abs(nL - target) < best[0]: best[0] = abs(nL - target); best[1] = path + [i]
                continue
            if e[1] in used_nodes: continue
            dfs(start, e[1], used_nodes | {e[1]}, used_ways | {wid}, nL, path + [i])
    for n in list(out):
        dfs(n, n, frozenset([n]), frozenset(), 0, [])
    if best[1] is None: sys.exit("no cycle")
    loop = []
    for i in best[1]:
        pts = edges[i][2]; loop.extend(pts if not loop else pts[1:])
    print(f"cycle length {length(loop):.0f} m (target {target:.0f}), {len(best[1])} ways: " + " > ".join(str(edges[i][4]) for i in best[1] if edges[i][4]))
if rev: loop = loop[::-1]
if math.dist(loop[0], loop[-1]) < 0.5: loop = loop[:-1]
# area sign: screen coords (y down): positive shoelace = clockwise on screen
area = sum(loop[i][0] * loop[(i + 1) % len(loop)][1] - loop[(i + 1) % len(loop)][0] * loop[i][1] for i in range(len(loop))) / 2
print(f"lap {length(loop + loop[:1]):.0f} m, direction {'clockwise' if area > 0 else 'anticlockwise'}")
json.dump({'loop': loop, 'pit': pit}, open(dst, 'w'))
