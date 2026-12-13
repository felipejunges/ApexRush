"""straight.py <traced.json>: find main straight next to the pit lane and the pit side."""
import json, math, sys
d = json.load(open(sys.argv[1])); P = d['loop']; pit = d['pit']; n = len(P)
cum = [0.0]
for i in range(1, n): cum.append(cum[-1] + math.dist(P[i - 1], P[i]))
L = cum[-1] + math.dist(P[-1], P[0])
if not pit: print("no pit lane"); sys.exit()
# pit lane middle third points; nearest loop index for each
mid = pit[len(pit) // 3: 2 * len(pit) // 3] or pit
votes = []
for q in mid:
    i = min(range(n), key=lambda k: math.dist(P[k], q))
    t = (P[(i + 1) % n][0] - P[i - 1][0], P[(i + 1) % n][1] - P[i - 1][1])
    nx, ny = -t[1], t[0]
    votes.append((i, 1 if (q[0] - P[i][0]) * nx + (q[1] - P[i][1]) * ny > 0 else -1, math.dist(P[i], q)))
side = 1 if sum(v[1] for v in votes) > 0 else -1
idx = sorted(v[0] for v in votes)
print(f"pit side {'RIGHT (+1)' if side > 0 else 'LEFT (-1)'}  ({sum(1 for v in votes if v[1] == side)}/{len(votes)} votes, pit lane {min(v[2] for v in votes):.0f}-{max(v[2] for v in votes):.0f} m from track)")
print(f"pit lane alongside s = {cum[idx[0]]:.0f} .. {cum[idx[-1]]:.0f} (lap {L:.0f})")
