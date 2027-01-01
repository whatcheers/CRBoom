from depth import *
from scipy.ndimage import map_coordinates
dem=np.load(base/'../../../../downtown-walk/data/rasters.npz')['dem']
assert dem.shape==(1641,1641)
pairs=[]
for f in json.loads(contours.read_bytes())['features']:
    for path in f["geometry"]["paths"]:
        lo,la=np.array(path).T
        la=np.radians(la)
        lo=np.radians(lo+91.668)
        X=R*np.arctanh(np.sin(lo)*np.cos(la))
        Z=R*(np.arctan(np.tan(la)/np.cos(lo))-np.radians(41.977))
        mask=(abs(X)<=820)&(abs(Z)<=820)
        X,Z=X[mask],Z[mask]
        # common.raster_origin and common.samp use 1m from -820, north first index
        a=map_coordinates(dem,[820+Z,820+X],order=1)-f["attributes"]["ELEVATION"]*.3048
        b=cm[np.rint(Z/10).astype(int)+570,np.rint(X/10).astype(int)+250]/100.
        pairs.extend(zip(a,b))
a,b=np.array(pairs).T
print(len(a),np.nanmedian(a),np.nanmedian(b),np.nanmedian(abs(a-b)),np.nanmedian(abs(a-b/.3048)))
asset=base.parents[1]/"Assets/Resources/Dirt/bed.bytes"
assert asset.read_bytes()==cm.tobytes(), "Generated grid differs from Unity asset"
print('zeros total, southern, rank zero',np.sum(cm==0),np.sum(cm[:100]==0),np.sum(rank[j,i]==0))
