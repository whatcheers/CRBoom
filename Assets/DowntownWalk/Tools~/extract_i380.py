import sys, json, math, xml.etree.ElementTree as ET
OSM = r'C:\Users\whatcheer\CLIT\playground\3d-render\downtown-walk\data\osm\world_2026-12-14.osm'
OUT = sys.argv[1]
R_ = 6378137.
def xy(lat, lon):
    la, lo = math.radians(lat), math.radians(lon+91.668); B = math.sin(lo)*math.cos(la)
    return (.5*R_*math.log((1+B)/(1-B)), R_*(math.atan(math.tan(la)/math.cos(lo))-math.radians(41.977)))
nodes = {}; ways = []
for ev, e in ET.iterparse(OSM):
    if e.tag == 'node':
        nodes[e.get('id')] = (float(e.get('lat')), float(e.get('lon'))); e.clear()
    elif e.tag == 'way':
        t = {c.get('k'): c.get('v') for c in e.findall('tag')}
        if t.get('highway') in ('motorway', 'motorway_link'):
            ways.append((e.get('id'), t, [n.get('ref') for n in e.findall('nd')]))
        e.clear()
main = [w for w in ways if w[1]['highway'] == 'motorway' and '380' in w[1].get('ref', '')]
mainnodes = set(n for w in main for n in w[2])
links = [w for w in ways if w[1]['highway'] == 'motorway_link']
chosen = list(main)
# whole ramps: from I-380 along the links until they meet a street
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
json.dump(dict(ways=out), open(OUT,'w'))
print(len(main), 'mainline', len(chosen)-len(main), 'links', sum(1 for o in out if o['bridge']))
