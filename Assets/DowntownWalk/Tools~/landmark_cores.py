"""Works out the solid inside each detailed landmark, so Unity can break it like a plain building.

Input:  Library/LandmarkGeometry.bin (written by Alliant Tower > Build Downtown Scene) and Assets/DowntownWalk/landmarks.json
Output: Assets/DowntownWalk/landmark_cores.json
Run from the unity folder, with a Python that has numpy and shapely 2.1+, then run Build Downtown Scene again:
    ../../downtown-walk/.venv/Scripts/python.exe Assets/DowntownWalk/Tools~/landmark_cores.py

Each landmark is sliced at several heights. The slices give closed outlines; a loop is inside the building if the walls
around it face away from it, and a courtyard if they face into it.
"""
import json, math
import numpy as np
import shapely
from shapely.geometry import LineString, Polygon, box
from shapely.ops import unary_union
from shapely import affinity

BRIDGE = .4      # gaps in a wall narrower than twice this are closed
INSET = .3       # the core stays this far inside the real walls
DROP = .08       # and this far under the real roofs
TILE = 48        # larger complexes are divided into sections about this size (m)

data = open('Library/LandmarkGeometry.bin', 'rb').read()
marks = json.load(open('Assets/DowntownWalk/landmarks.json'))['landmarks']
tris, at = [], 0
for _ in marks:
    n = int(np.frombuffer(data, '<i4', 1, at)[0]); at += 4
    tris.append(np.frombuffer(data, '<f4', n * 9, at).reshape(n, 3, 3).astype(float)); at += n * 36


def polygons(g):
    return [p for p in getattr(g, 'geoms', [g]) if p.geom_type == 'Polygon' and p.area > 0]


def inside(t, normal, y, outline=None):
    """Area inside the building at height y. The outline closes walls that were never modelled, such as party walls."""
    above = t[:, :, 1] > y
    cut = np.nonzero(above.any(1) & ~above.all(1))[0]
    lines, mids, outs = [], [], []
    for i in cut:
        p = []
        for a, b in ((0, 1), (1, 2), (2, 0)):
            if above[i, a] != above[i, b]:
                u, v = t[i, a], t[i, b]
                p.append(u + (v - u) * ((y - u[1]) / (v[1] - u[1])))
        a, b = p[0][[0, 2]], p[1][[0, 2]]
        if np.hypot(*(b - a)) < .01: continue
        lines.append(LineString([a, b])); mids.append((a + b) / 2)
        n = normal[i][[0, 2]]; outs.append(n / (np.hypot(*n) + 1e-9))
    if not lines: return Polygon()
    walls = unary_union([l.buffer(BRIDGE, cap_style='square') for l in lines] + ([outline.buffer(BRIDGE)] if outline is not None else []))
    tree = shapely.STRtree(lines)
    rooms = []
    for p in polygons(walls):
        for ring in p.interiors:
            hole = Polygon(ring)
            if hole.area < 1.5: continue
            vote = 0
            for k in tree.query(hole.buffer(BRIDGE * 1.6)):
                m = shapely.Point(mids[k] + outs[k] * BRIDGE * 1.3)
                q = shapely.Point(mids[k] - outs[k] * BRIDGE * 1.3)
                vote += lines[k].length * (int(hole.contains(q)) - int(hole.contains(m)))
            if vote > 0: rooms.append(hole.buffer(BRIDGE, join_style='mitre'))
    return unary_union(rooms) if rooms else Polygon()


def levels(t, normal, area):
    """Heights of the roofs that matter."""
    size = np.linalg.norm(normal, axis=1) / 2
    up = normal[:, 1] / (2 * size + 1e-12) > .98
    y, a = t[up][:, 0, 1], size[up]
    order = np.argsort(y); out = []
    for h, s in zip(y[order], a[order]):
        if out and h - out[-1][0] < .8:
            o = out[-1]; o[2] = h if s > o[3] else o[2]; o[3] = max(o[3], s); o[1] += s
        else: out.append([h, s, h, s])
    return [(o[2], o[1]) for o in out]


def clean(g):
    g = g.buffer(-INSET, join_style='mitre').buffer(-.5, join_style='mitre').buffer(.5, join_style='mitre')
    g = g.simplify(.3)
    return unary_union([p for p in polygons(g) if p.area > 4])


parts = []
for number, (mark, t) in enumerate(zip(marks, tris)):
    name = mark['name'] or f'Landmark {number}'
    if len(t) == 0: print(name, 'has no detailed geometry'); continue
    normal = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0])
    foot = Polygon(list(zip(mark['x'], mark['z']))).buffer(0)
    ground = np.percentile(t[:, :, 1].min(1), 1) + 1.2
    outline = foot.exterior if len(mark['x']) < 20 else None
    seen = {}

    def slice_at(y):
        y = round(y * 4) / 4
        if y not in seen: seen[y] = inside(t, normal, y, outline)
        return seen[y]

    def wall_length(where, heights):
        total = 0
        for y in heights:
            tops_y = t[:, :, 1]
            hit = (tops_y.max(1) > y) & (tops_y.min(1) <= y) & (np.abs(normal[:, 1]) < .1 * (np.linalg.norm(normal, axis=1) + 1e-9)) & (np.linalg.norm(normal, axis=1) > 1.5)      # not steel legs
            c = t[hit]; keep = shapely.intersects_xy(where, c[:, :, 0].mean(1), c[:, :, 2].mean(1)) if len(c) else np.zeros(0, bool)
            c = c[keep]; total += np.hypot(np.ptp(c[:, :, 0], axis=1), np.ptp(c[:, :, 2], axis=1)).sum() if len(c) else 0
        return total / len(heights)

    # direction of the longest side, for dividing big complexes up
    q = foot.minimum_rotated_rectangle.exterior.coords
    e = max(((q[i + 1][0] - q[i][0], q[i + 1][1] - q[i][1]) for i in range(2)), key=lambda v: math.hypot(*v))
    ang = math.degrees(math.atan2(e[1], e[0])); x0, z0, x1, z1 = affinity.rotate(foot, -ang, origin=(0, 0)).bounds
    nx, nz = (max(1, round((x1 - x0) / TILE)), max(1, round((z1 - z0) / TILE))) if foot.area > 6000 else (1, 1)
    mid = t[:, :, [0, 2]].mean(1)
    made = 0
    for i in range(nx):
        for k in range(nz):
            far = 50
            tile = box(x0 + (x1 - x0) * i / nx - (far if i == 0 else 0), z0 + (z1 - z0) * k / nz - (far if k == 0 else 0), x0 + (x1 - x0) * (i + 1) / nx + (far if i == nx - 1 else 0), z0 + (z1 - z0) * (k + 1) / nz + (far if k == nz - 1 else 0))
            tile = affinity.rotate(tile, ang, origin=(0, 0))
            here = shapely.contains_xy(tile, mid[:, 0], mid[:, 1]) if nx * nz > 1 else np.ones(len(t), bool)
            if not here.any(): continue
            size = min(foot.area, tile.area)
            tops = [h for h, a in levels(t[here], normal[here], size) if h > ground + 2 and a > max(12, size * .01)]
            rows, base = [], ground - 1.2
            for top in tops:
                lo = max(base, ground)
                at = np.linspace(lo + (top - lo) * .2, top - min(.35, (top - lo) * .2), int(min(16, max(2, (top - lo) / 1.5))))
                shots = [slice_at(y).intersection(tile) if nx * nz > 1 else slice_at(y) for y in at]
                area = clean(unary_union(shots))
                if area.is_empty:
                    if rows: base = top
                    continue
                # Where the upper part has no walls under it (a conveyor, an overhang), start it where its walls start
                split = None
                for j in range(1, len(at)):
                    if at[j] - lo < 3: continue
                    low, high = clean(unary_union(shots[:j])), clean(unary_union(shots[j:]))
                    extra = high.difference(low.buffer(1))
                    if extra.area < max(40, .2 * high.area): continue
                    near = extra.buffer(INSET + .5)
                    if wall_length(near, at[:j]) > .35 * wall_length(near, at[j:]): continue
                    if split is None or extra.area > split[0] * .97: split = (max(extra.area, split[0] if split else 0), (at[j - 1] + at[j]) / 2, low, high)
                if split:
                    _, y, low, high = split
                    if not low.is_empty: rows.append([base, y, low])
                    rows.append([y, top - DROP, high])
                else: rows.append([base, top - DROP, area])
                base = top - DROP
            # Drop floor levels where hardly any roof shows, and ones too close to the next: ledges and sills, not storeys
            j = 0
            while j < len(rows) - 1:
                shown = rows[j][2].difference(rows[j + 1][2].buffer(.6)).area
                close = rows[j + 1][1] - rows[j][1] < 2.2
                if rows[j + 1][2].difference(rows[j][2].buffer(1)).area > 40: j += 1; continue       # overhang: keep
                if shown < max(12, size * .02) or close and shown < rows[j + 1][2].area * .5:
                    rows[j + 1][0] = rows[j][0]
                    rows[j + 1][2] = rows[j + 1][2] if shown < max(12, size * .02) else clean(rows[j][2].union(rows[j + 1][2]).buffer(INSET + .01))
                    rows.pop(j); j = max(0, j - 1)
                else: j += 1
            out = []
            for b, h, g in rows:
                flat, walls = [], []
                for p in polygons(g):
                    for c in shapely.constrained_delaunay_triangles(p).geoms: flat += [round(v, 3) for xy in list(c.exterior.coords)[:3] for v in xy]
                    p = shapely.geometry.polygon.orient(p)                       # outside on the right of every edge
                    for ring in (p.exterior, *p.interiors):
                        c = list(ring.coords)
                        for u, v in zip(c, c[1:]): walls += [round(n, 3) for n in (*u, *v)]
                out.append(dict(bottom=round(b, 3), top=round(h, 3), roof=flat, walls=walls))
            if not out:                                                             # only odds and ends here: they go to the nearest section
                parts.append(dict(name='', landmark=number, pad=[], tile=[round(v, 3) for xy in list(tile.exterior.coords)[:4] for v in xy], tiled=True, levels=[]))
                continue
            made += 1
            title = name if nx * nz == 1 else f'{name} {made}'
            pad = []
            for p in polygons(foot.intersection(tile)):
                for c in shapely.constrained_delaunay_triangles(p.simplify(.05)).geoms: pad += [round(v, 3) for xy in list(c.exterior.coords)[:3] for v in xy]
            parts.append(dict(name=title, landmark=number, pad=pad, tile=[round(v, 3) for xy in list(tile.exterior.coords)[:4] for v in xy], tiled=nx * nz > 1, levels=out))
            print(f"{title}: {sum(here)} triangles, levels " + ' '.join((f'({b:.1f}..)' if k == 0 and b > ground + 2 else '') + f'{h:.1f}:{g.area:.0f}' for k, (b, h, g) in enumerate(rows)))
    if not made: print(name, 'NO CORE')
json.dump(dict(parts=parts), open('Assets/DowntownWalk/landmark_cores.json', 'w'))
print(len(parts), 'parts')
