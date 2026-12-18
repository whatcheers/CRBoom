using UnityEngine;

namespace AlliantTower
{
    // One world-space volume shared by all shells. X/Z are contiguous, height is texture depth.
    [RequireComponent(typeof(Camera))]
    public sealed class SummitDust : MonoBehaviour
    {
        const int N = 96, Plane = N*N, H = 16;
        const float Cell = 48, Step = .25f;
        static SummitDust active;
        float[] density = new float[Plane*H], scratch = new float[Plane*H];
        Vector3 origin;
        Texture3D volume;
        Material material;
        Camera eye;
        float age, tick, mass, frame = .016f;
        int divisor = 3;
        DepthTextureMode added;

        public static void StartBlast(Vector3 point)
        {
            if (!active)
            {
                var cam = Camera.main;
                if (!cam) return;
                active = cam.gameObject.AddComponent<SummitDust>();
                active.origin = new Vector3(point.x - Cell*N/2, -24, point.z - Cell*N/2);
            }
            active.Recenter(point);
            active.age = 0;
            active.Inject(point, 300);
        }

        public static void Emit(Vector3 point, float size)
        {
            if (active) active.Inject(point, Mathf.Clamp(size, 10, 65));
        }

        void Awake()
        {
            eye = GetComponent<Camera>();
            added = DepthTextureMode.Depth & ~eye.depthTextureMode;
            eye.depthTextureMode |= added;
            material = new Material(Resources.Load<Shader>("SummitDust"));
            volume = new Texture3D(N,N,H,TextureFormat.RFloat,false)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            material.SetTexture("_Field",volume);
            tick = Step;
        }

        // Keep the whole district inside the simulation when changing targets.
        void Recenter(Vector3 point)
        {
            int dx = Mathf.RoundToInt((point.x-origin.x)/Cell)-N/2;
            int dz = Mathf.RoundToInt((point.z-origin.z)/Cell)-N/2;
            if (Mathf.Max(Mathf.Abs(dx),Mathf.Abs(dz)) < N/2-24) return;
            System.Array.Clear(scratch,0,scratch.Length);
            int first = Mathf.Max(1,1-dx), end = Mathf.Min(N-1,N-1-dx);
            if (first < end)
                for (int y=1;y<H-1;y++)
                    for (int z=Mathf.Max(1,1-dz);z<Mathf.Min(N-1,N-1-dz);z++)
                        System.Array.Copy(density,y*Plane+(z+dz)*N+first+dx,
                            scratch,y*Plane+z*N+first,end-first);
            (density,scratch) = (scratch,density);
            origin += new Vector3(dx*Cell,0,dz*Cell);
            tick = Step;
        }

        void Inject(Vector3 p, float size)
        {
            int cx = Mathf.FloorToInt((p.x-origin.x)/Cell), cz = Mathf.FloorToInt((p.z-origin.z)/Cell);
            int r = Mathf.CeilToInt(size/Cell);
            for (int z = Mathf.Max(1,cz-r); z <= Mathf.Min(N-2,cz+r); z++)
                for (int x = Mathf.Max(1,cx-r); x <= Mathf.Min(N-2,cx+r); x++)
                {
                    float weight = Mathf.Max(0,1f-((x-cx)*(x-cx)+(z-cz)*(z-cz))/(float)(r*r));
                    int i = Plane + z*N+x;
                    density[i] = Mathf.Min(4,density[i]+weight*size*.024f);
                }
        }

        void Simulate()
        {
            float lift = .105f * Mathf.Clamp01(1-age/28);
            float fall = .024f * Mathf.Clamp01((age-24)/30);
            mass = 0;
            for (int y=1; y<H-1; y++)
                for (int z=1; z<N-1; z++)
                    for (int x=1, i=y*Plane+z*N+1; x<N-1; x++,i++)
                    {
                        float v = density[i]*(.914f-lift-fall)
                            + .043f*density[i-1] + .008f*density[i+1]
                            + .008f*(density[i-N]+density[i+N])
                            + (.007f+lift)*density[i-Plane] + (.007f+fall)*density[i+Plane];
                        scratch[i] = v;
                        mass += v;
                    }
            (density,scratch) = (scratch,density);
            volume.SetPixelData(density,0);
            volume.Apply(false);
        }

        void Update()
        {
            age += Time.deltaTime;
            if (age >= 65) { enabled=false; Destroy(this); return; }
            tick += Time.deltaTime;
            if (tick >= Step) { tick %= Step; Simulate(); }
            frame = Mathf.Lerp(frame,Time.unscaledDeltaTime,.035f);
            if (frame > .016f) divisor=3;
            else if (frame < .012f) divisor=2;
            float obscuration = Mathf.Clamp01(mass/1900f)*Mathf.SmoothStep(0,1,age/10);
            if (AtmosphereController.Instance)
                AtmosphereController.Instance.SetDust(Mathf.Max(obscuration,
                    Mathf.MoveTowards(AtmosphereController.Instance.Dust,0,Time.deltaTime*.04f))
                    * Mathf.Clamp01((65-age)/5));
        }

        // Composite after transparent smoke and the front so dust veils both.
        void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            var low = RenderTexture.GetTemporary(Mathf.Max(1,src.width/divisor),Mathf.Max(1,src.height/divisor),
                0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            low.filterMode = FilterMode.Point;
            material.SetVector("_Origin",origin);
            material.SetVector("_InvSpan",new Vector4(1/(Cell*N),1/(Cell*N),1/(H*24f),0));
            material.SetMatrix("_ViewToWorld",eye.cameraToWorldMatrix*eye.projectionMatrix.inverse);
            material.SetFloat("_Fade",Mathf.Lerp(.12f,.035f,age/20)*Mathf.Clamp01((65-age)/45));
            material.SetFloat("_Light",1-.85f*AtmosphereController.NightFactor);
            Graphics.Blit(src,low,material,0);
            material.SetTexture("_Low",low);
            Graphics.Blit(src,dst,material,1);
            RenderTexture.ReleaseTemporary(low);
        }

        void OnDestroy()
        {
            if (active == this) active=null;
            if (eye) eye.depthTextureMode &= ~added;
            if (AtmosphereController.Instance) AtmosphereController.Instance.SetDust(0);
            Destroy(material);
            Destroy(volume);
        }
    }
}
