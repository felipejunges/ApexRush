#!/bin/bash
# fetch.sh name s w n e
q="[out:json][timeout:90];(way[\"highway\"=\"raceway\"]($2,$3,$4,$5);relation[\"type\"=\"route\"][\"route\"~\"raceway|racetrack|motor\"]($2,$3,$4,$5);relation[\"sport\"=\"motor\"]($2,$3,$4,$5););out geom tags;"
curl -s -m 120 -A "track-shape-tool/1.0" --data-urlencode "data=$q" https://overpass-api.de/api/interpreter -o "$1.json"
echo "$1 $(stat -c%s "$1.json") bytes"
