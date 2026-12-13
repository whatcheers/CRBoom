"""Lists the Quaker Oats conveyors, which fall like bridges and not like buildings, from downtown-walk's parts list.

Output: Assets/DowntownWalk/landmark_bridges.json (paths and legs in scene coordinates: x east, y up, z north)
Run from the unity folder:  ../../downtown-walk/.venv/Scripts/python.exe Assets/DowntownWalk/Tools~/landmark_bridges.py
"""
import json, os, sys
out = os.path.abspath('Assets/DowntownWalk/landmark_bridges.json')
os.chdir('../../downtown-walk/scripts'); sys.path.insert(0, '.')
import plant
s = plant.site('quaker')
bridges = []
for name, w, h, P, *_ in s.beam:
    path = []
    for u, v, z in P: x, y = s.W(u, v); path += [round(float(x), 3), round(float(z), 3), round(float(y), 3)]
    bridges.append(dict(name=name, width=w, height=h, path=path))
legs = []
for u, v, w, t in s.legs: x, y = s.W(u, v); legs += [round(float(x), 3), round(float(t), 3), round(float(y), 3)]
json.dump(dict(bridges=bridges, legs=legs), open(out, 'w'), indent=1)
print(len(bridges), 'bridges', len(legs) // 3, 'legs', bridges[0])
