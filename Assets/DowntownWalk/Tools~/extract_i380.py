"""I-380, the freeway part of US 30 / US 151, and their ramps, from the OSM snapshots, for I380Builder.cs.

  python extract_i380.py [out.json]        default out: ../i380_ways.json

Reads the world snapshot and every per-area snapshot in downtown-walk/data/world_manifest.json. The world file comes first and
wins for a way that is in both, so the roads downtown do not change. US 30 east of its last interchange (highway=trunk) has
level crossings, which guardrails would close, so only highway=motorway is taken.
"""
import json, math, sys, xml.etree.ElementTree as ET
from pathlib import Path

HERE = Path(__file__).resolve().parent
DW = HERE.parents[4] / 'downtown-walk'
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else HERE.parent / 'i380_ways.json'
R_ = 6378137.


def xy(lat, lon):
    la, lo = math.radians(lat), math.radians(lon+91.668); B = math.sin(lo)*math.cos(la)
    return (.5*R_*math.log((1+B)/(1-B)), R_*(math.atan(math.tan(la)/math.cos(lo))-math.radians(41.977)))


manifest = json.loads((DW / 'data/world_manifest.json').read_text(encoding='utf-8'))
snapshots = list(dict.fromkeys([manifest['osm_snapshot']] + [a['osm_snapshot'] for a in manifest['areas'] if a.get('osm_snapshot')]))
NON_STREET_HW = {
    'motorway', 'motorway_link', 'footway', 'cycleway', 'path', 'service',
    'steps', 'pedestrian', 'track', 'bridleway', 'corridor', 'proposed', 'construction'
}
nodes, ways, seen, world, street_nodes = {}, [], set(), set(), set()
for snap in snapshots:
    path = DW / snap
    if not path.exists():
        print('no snapshot yet:', snap); continue
    for ev, e in ET.iterparse(path):
        if e.tag == 'node':
            nodes.setdefault(e.get('id'), (float(e.get('lat')), float(e.get('lon')))); e.clear()
        elif e.tag == 'way':
            t = {c.get('k'): c.get('v') for c in e.findall('tag')}
            hw = t.get('highway')
            nds = [n.get('ref') for n in e.findall('nd')]
            if hw in ('motorway', 'motorway_link') and e.get('id') not in seen:
                seen.add(e.get('id'))
                if snap == snapshots[0]: world.add(e.get('id'))
                ways.append((e.get('id'), t, nds))
            elif hw and hw not in NON_STREET_HW:
                street_nodes.update(nds)
            e.clear()

areas = [a['bounds'] for a in manifest['areas']]


def on_map(w):
    """Some of it is on an area. Ways of the world snapshot always stay: chains are measured from their ends."""
    if w[0] in world: return True
    pts = [xy(*nodes[n]) for n in w[2] if n in nodes]
    return any(x0 <= x < x1 and y0 <= y < y1 for x, y in pts for x0, y0, x1, y1 in areas)


refs = lambda w: [r.strip() for r in w[1].get('ref', '').split(';')]
main = [w for w in ways if w[1]['highway'] == 'motorway' and ('I 380' in refs(w) or 'US 30' in refs(w)) and on_map(w)]
mainnodes = set(n for w in main for n in w[2])
links = [w for w in ways if w[1]['highway'] == 'motorway_link' and on_map(w)]
chosen = list(main)
# whole ramps: from the freeways along the links until they meet a street
reach, left, grew = set(mainnodes), list(links), True
while grew:
    grew = False
    for w in list(left):
        if w[2][0] in reach or w[2][-1] in reach:
            chosen.append(w); left.remove(w); reach.update((w[2][0], w[2][-1])); grew = True
out = []
for wid, t, ns in chosen:
    pts = [list(xy(*nodes[n])) for n in ns if n in nodes]
    out.append(dict(id=wid, hw=t['highway'], road_ref=t.get('ref',''), oneway=t.get('oneway',''), bridge=t.get('bridge',''),
        layer=t.get('layer',''), lanes=t.get('lanes',''), n0=ns[0], n1=ns[-1], pts=[round(v,2) for p in pts for v in p]))
link_street_nodes = sorted({
    n for o in out if o['hw'] == 'motorway_link' for n in (o['n0'], o['n1']) if n in street_nodes
})
OUT.write_text(json.dumps(dict(ways=out, street_nodes=link_street_nodes)))
print(len(main), 'mainline', len(chosen)-len(main), 'links', sum(1 for o in out if o['bridge']), 'bridges', len(link_street_nodes), 'street_nodes ->', OUT)
