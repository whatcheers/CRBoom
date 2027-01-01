using UnityEngine;
using System.IO;

namespace CedarRally
{
    // Local impression map for the single forward pass in the digging demo.
    sealed class DigSurface
    {
        const int Size = 1536;
        const float Scale = 48, Pitch = .216f;
        readonly Texture2D marks, earth;
        readonly Vector2 corner;
        Vector2 previous;
        float distance;

        public DigSurface(Material sheet, Vector3 start, float yaw, string[] args)
        {
            int key = System.Array.IndexOf(args, "-digEarth");
            if (key < 0 || key+1 >= args.Length) throw new System.ArgumentException("Supply -digEarth with the earth texture path");
            earth = new Texture2D(2,2,TextureFormat.RGBA32,true);
            if (!earth.LoadImage(File.ReadAllBytes(args[key+1]),true)) throw new InvalidDataException("Invalid earth texture");
            earth.anisoLevel = 8;
            var centre = start + Quaternion.Euler(0,yaw,0)*Vector3.forward*10;
            corner = new Vector2(centre.x,centre.z) - Vector2.one*(Size*.5f/Scale);
            marks = new Texture2D(Size,Size,TextureFormat.R8,false,true) { wrapMode = TextureWrapMode.Clamp };
            marks.SetPixelData(new byte[Size*Size],0);
            marks.Apply(false);
            sheet.SetVector("_StampArea",new Vector4(corner.x,corner.y,Scale/Size,1f/Size));
            sheet.SetTexture("_Imprints",marks);
            sheet.SetTexture("_Earth",earth);
            sheet.EnableKeyword("DIG_PREVIEW");
        }

        public void Stamp(Transform machine)
        {
            var pos = new Vector2(machine.position.x,machine.position.z);
            float step = Vector2.Distance(previous,pos);
            if (step < .015f) return;
            previous = pos;
            if (step > 1) { distance = 0; return; }
            distance += step;
            var f = new Vector2(machine.forward.x,machine.forward.z).normalized;
            var r = new Vector2(f.y,-f.x);
            var data = marks.GetRawTextureData<byte>();
            for (int side=-1;side<=1;side+=2)
            {
                var centre = (pos + r*(side*1.0668f) - f*1.42f - corner)*Scale;
                int radius = Mathf.CeilToInt((step+.38f)*Scale);
                for (int y=(int)centre.y-radius;y<=centre.y+radius;y++)
                for (int x=(int)centre.x-radius;x<=centre.x+radius;x++)
                {
                    if (x<1 || y<1 || x>=Size-1 || y>=Size-1) continue;
                    var delta = (new Vector2(x+.5f,y+.5f)-centre)/Scale;
                    float across = Mathf.Abs(Vector2.Dot(delta,r)), along = Vector2.Dot(delta,f);
                    if (across>.2794f || along>0 || along < -step-.025f) continue;
                    float phase = Mathf.Repeat(distance+along,Pitch);
                    data[y*Size+x] = (byte)(phase<.049f ? 255 : phase<.08f ? 20 : 104);
                }
            }
            marks.Apply(false);
        }

        public void Dispose()
        {
            Object.Destroy(marks);
            Object.Destroy(earth);
        }
    }
}
