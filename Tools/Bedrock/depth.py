from pathlib import Path
import json, requests, numpy as np
from PIL import Image
from scipy.ndimage import distance_transform_edt
from concurrent.futures import ThreadPoolExecutor

base=Path(__file__).resolve().parent
url="https://programs.iowadnr.gov/geospatial/rest/services/Geology/BedrockGeology/MapServer"
bbox="-91.7,41.93,-91.57,42"
def fetch(name,operation,**params):
    path=base/name
    if not path.exists():
        r=requests.get(url+'/'+operation+'?'+requests.compat.urlencode(params,safe=",:") ,timeout=90)
        r.raise_for_status()
        if params['f']=='json':
            assert 'error' not in r.json(),r.text
        else:
            assert r.content.startswith(b'\x89PNG'),r.text[:200]
        path.write_bytes(r.content)
    return path

png=fetch("test.png","export",f="image",bbox=bbox,bboxSR=4326,imageSR=4326,layers="show:8",size="1300,700",format="png32",transparent="true")
rgba=np.asarray(Image.open(png))
assert rgba.shape==(700,1300,4) and (rgba[:,:,3]==255).all()
strip=fetch("south.png","export",f="image",bbox="-91.7,41.92,-91.57,41.93",bboxSR=4326,imageSR=4326,layers="show:8",size="1300,100",format="png32",transparent="true")
south=np.asarray(Image.open(strip))
assert south.shape==(100,1300,4) and (south[:,:,3]==255).all()
colors,ix=np.unique(rgba.reshape(-1,4),axis=0,return_inverse=True)
rank=len(colors)-1-ix.reshape(700,1300)
def identify(pair):
    j,i=pair
    point=f"{-91.7+(i+.5)*.0001:.8f},{42-(j+.5)*.0001:.8f}"
    file=fetch(f"point-{i}-{j}.json","identify",f='json',geometry=point,geometryType="esriGeometryPoint",sr=4326,layers="all:8",tolerance=1,mapExtent=bbox,imageDisplay="1300,700,96")
    value=float(json.loads(file.read_bytes())['results'][0]['attributes']['Stretch.Pixel Value'])
    print(rank[j,i],point,value,flush=True)
    return value
levels=np.arange(len(colors))
points=[np.unravel_index(distance_transform_edt(rank==c).argmax(),rank.shape) for c in levels]
with ThreadPoolExecutor(3) as pool:
    values=list(pool.map(identify,points))
contours=fetch("lines.json","7/query",f="json",geometry=bbox,geometryType="esriGeometryEnvelope",inSR=4326,outSR=4326,outFields="CONTOUR,ELEVATION",returnGeometry="true")
print([f['attributes'] for f in json.loads(contours.read_bytes())['features']][:15])
palette={tuple(c):len(colors)-1-n for n,c in enumerate(colors)}
extra,indices=np.unique(south.reshape(-1,4),axis=0,return_inverse=True)
south_rank=np.array([palette[tuple(c)] for c in extra])[indices.reshape(100,1300)]
rank=np.vstack((rank,south_rank))
# Inverse of downtown-walk/scripts/common.py xy (spherical transverse Mercator).
R=6378137.
x=np.arange(-2500,7501,10)[None,:]/R
angle=np.arange(-5700,2431,10)[:,None]/R+np.radians(41.977)
lat=np.degrees(np.arcsin(np.sin(angle)/np.cosh(x)))
lon=np.degrees(np.arctan2(np.sinh(x),np.cos(angle)))-91.668
i=np.floor((lon+91.7)*10000).astype(int)
j=np.floor((42-lat)*10000).astype(int)
assert (i>=0).all() and (j>=0).all() and (np.diff(values)>=0).all()
cm=np.rint(np.array(values)[rank[j,i]]*30.48).astype("<u2")
assert cm.shape==(814,1001) and cm.max()<65535
cm.tofile(base/"bed.bytes")
print(cm.min(),cm.max(),cm[586,286],lon[586,286],lat[586,286])
