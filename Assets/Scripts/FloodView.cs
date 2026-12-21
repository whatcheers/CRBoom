using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    public sealed class FloodView : MonoBehaviour
    {
        Transform water, craft, rotor, ladder;
        Material orange, white, dark;
        AudioSource alarm;
        AudioClip deanScream;
        bool playedScream;
        GUIStyle label;
        static readonly Color Amber = new Color(1,.73f,.2f);
        static readonly Color Ink = new Color(.025f,.06f,.1f,.93f);

        Transform Part(Transform parent, Vector3 p, Vector3 size, Material mat, PrimitiveType shape = PrimitiveType.Cube)
        {
            var obj = GameObject.CreatePrimitive(shape);
            obj.GetComponent<Collider>().enabled = false;
            obj.GetComponent<Renderer>().sharedMaterial = mat;
            obj.transform.SetParent(parent,false);
            obj.transform.localPosition = p;
            obj.transform.localScale = size;
            return obj.transform;
        }

        void Start()
        {
            if (Application.isBatchMode) { enabled = false; return; }
            water = Part(transform,Vector3.zero,new Vector3(560,1,560),
                Resources.Load<Material>("CityLife/CedarRiverWater"),PrimitiveType.Plane);
            water.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            alarm = gameObject.AddComponent<AudioSource>();
            alarm.clip = Resources.Load<AudioClip>("Sounds/flood-siren");
            alarm.volume = .65f;
            deanScream = Resources.Load<AudioClip>("DeanScream");
            if (alarm.clip && HighWater.Elapsed < 12) alarm.Play();
            var shader = Shader.Find("Standard");
            orange = new Material(shader){color=new Color(1,.21f,.025f)};
            white = new Material(shader){color=Color.white};
            dark = new Material(shader){color=new Color(.04f,.09f,.13f)};
            craft = new GameObject("River Rescue").transform;
            craft.SetParent(transform,false);
            Part(craft,Vector3.zero,new Vector3(2.6f,2.6f,6),orange,PrimitiveType.Sphere);
            Part(craft,new Vector3(0,.25f,1.45f),new Vector3(2.46f,1.85f,3.4f),dark,PrimitiveType.Sphere);
            Part(craft,new Vector3(0,.25f,-4),new Vector3(.55f,.55f,5),white);
            Part(craft,new Vector3(0,1,-6),new Vector3(.22f,2,.95f),orange);
            Part(craft,new Vector3(0,1,0),new Vector3(.35f,2,.35f),dark);
            rotor = Part(craft,new Vector3(0,2,0),Vector3.one*.3f,dark);
            for(int i=0;i<2;i++)
                Part(rotor,Vector3.zero,new Vector3(42,.25f,1),dark).localRotation=Quaternion.Euler(0,90*i,0);
            ladder = new GameObject("Winch").transform;
            ladder.SetParent(craft,false);
            ladder.localPosition = Vector3.down;
            for(int i=-1;i<=1;i+=2)
            {
                Part(craft,new Vector3(i,-1.6f,0),new Vector3(.13f,.13f,4),dark);
                Part(craft,new Vector3(i,-1,0),new Vector3(.13f,1.2f,.13f),white);
                Part(craft,new Vector3(i*1.26f,0,0),new Vector3(.1f,.38f,1.25f),white);
                Part(craft,new Vector3(i*1.26f,0,0),new Vector3(.1f,1.25f,.38f),white);
                Part(ladder,new Vector3(i*.46f,-4,0),new Vector3(.07f,8,.07f),orange);
            }
            for(int i=1;i<=19;i++)
                Part(ladder,new Vector3(0,-i*.41f,0),new Vector3(.92f,.07f,.07f),white);
            Update();
        }

        void Update()
        {
            float t = HighWater.Elapsed;
            water.position = Vector3.up*HighWater.Height;
            if (t>12 && alarm.clip)
            {
                alarm.Stop();
                alarm.clip = null;
            }
            if (!playedScream && HighWater.Status(FloodPlayers.LocalId) == 1)
            {
                playedScream = true;
                if (deanScream) alarm.PlayOneShot(deanScream);
            }
            craft.gameObject.SetActive(HighWater.Roof != Vector3.zero);
            float approach = Mathf.Clamp01((360-t)/60);
            float depart = HighWater.Finished ? Mathf.Clamp01((Time.time-endTime)/6) : 0;
            if (!HighWater.Finished) endTime = Time.time;
            craft.position = HighWater.Roof + new Vector3(0,9.2f+.17f*Mathf.Sin(t*2),0)
                + new Vector3(0,95,-450)*approach + new Vector3(0,90,180)*depart*depart;
            rotor.localRotation = Quaternion.Euler(0,Time.time*1200,0);
            ladder.localScale = new Vector3(1,Mathf.InverseLerp(357,360,t)*(1-depart),1);
        }
        float endTime;

        void OnDestroy()
        {
            Destroy(orange);
            Destroy(white);
            Destroy(dark);
        }

        void Banner(float x,float y,string text,Color color,float width=400)
        {
            Rect box = new Rect(x-width/2,y,width,32);
            GameHUD.DrawRect(box,Ink);
            GameHUD.DrawRect(new Rect(box.x,y,4,32),color);
            label.normal.textColor=color;
            GUI.Label(box,text,label);
        }

        void OnGUI()
        {
            if (GameMenu.Open || GameHUD.MapOpen || !GameHUD.HudVisible) return;
            var old = GUI.matrix;
            float scale = GameMenu.ScaleGUI(), w = Screen.width/scale, h = Screen.height/scale;
            label ??= new GUIStyle(GUI.skin.label){fontSize=16,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter};
            var cam = Camera.main;
            if (cam && cam.transform.position.y < HighWater.Height)
                GameHUD.DrawRect(new Rect(0,0,w,h),new Color(.01f,.21f,.25f,.65f));
            var id = FloodPlayers.LocalId;
            byte state = HighWater.Status(id);
            float t = HighWater.Elapsed;
            int seconds = Mathf.Max(0,Mathf.CeilToInt((t<300?300:t<360?360:390)-t));
            string phase = t<300?"ROOF REVEAL":t<360?"RESCUE INBOUND":"BOARD NOW";
            Banner(w/2,82,$"{phase}   {seconds/60}:{seconds%60:00}     |     WATER   {HighWater.Height:0.0} m",Amber);
            if (HighWater.Finished)
                Banner(w/2,h*.38f,$"{(state==2?"RESCUED":state==1?"DROWNED":"LEFT BEHIND")}     |     {HighWater.Rescued} / {HighWater.Total} SAVED",Amber);
            else if (state!=0)
                Banner(w/2,115,state==1?"DROWNED   /   SPECTATING":"RESCUED   /   SPECTATING",Color.white);
            else if (HighWater.Wet(id)>0)
                Banner(w/2,h*.64f,$"GRAB A WALL OR ROCKET JUMP    {Mathf.Max(0,2-HighWater.Wet(id)):0.0} s",new Color(1,.38f,.24f));
            else if (t<10)
                Banner(w/2,115,"FLOOD WARNING   /   SEEK HIGH GROUND",Color.white);
            if (cam && HighWater.Roof!=Vector3.zero && !HighWater.Finished)
            {
                var p = cam.WorldToViewportPoint(HighWater.Roof + Vector3.up*3);
                float x = p.z>0?p.x:(p.x>.5f?0:1);
                float distance = Vector3.Distance(cam.transform.position,HighWater.Roof);
                Banner(Mathf.Clamp(x*w,85,w-85),Mathf.Clamp((1-p.y)*h,155,h-100),$"RESCUE   {distance:0} m",Color.cyan,164);
            }
            GUI.matrix = old;
        }
    }
}
