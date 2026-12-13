"""inject.py <TrackName> <cps.json>: replace that track's ControlPoints in Models/TrackDefinition.cs (run from the project root)."""
import json, sys
name, f = sys.argv[1], sys.argv[2]
pts=json.load(open(f))
p='Models/TrackDefinition.cs'; lines=open(p).read().split('\n')
out=[]; cur=[]
for x,y in pts:
    cur.append(f"({x}, {y})")
    if len(cur)==9: out.append(", ".join(cur)); cur=[]
if cur: out.append(", ".join(cur))
fm=['                '+l+(',' if i<len(out)-1 else '),') for i,l in enumerate(out)]
a=next(i for i,l in enumerate(lines) if l.strip()==f'Name = "{name}",')
c0=next(i for i in range(a,len(lines)) if 'ControlPoints = P(' in lines[i]); c1=c0+1
while lines[c1].startswith('                ('): c1+=1
lines[c0+1:c1]=fm
open(p,'w').write('\n'.join(lines))
