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
            bool flooding = HighWater.Active;
            water.gameObject.SetActive(flooding);
            if (flooding && !sounded)
            {
                sounded = true;
                if (alarm.clip && t < 12) alarm.Play();
            }
            if (HighWater.Finished && Time.time - endTime > 1 && !GameMenu.Open && Input.GetKeyDown(KeyCode.Return)) SessionManager.Again();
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
        bool sounded;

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

        // How many, the set of five, the water and the time left
        void Goal(Rect box, ulong id, float t, Rooftops roofs)
        {
            GameHUD.DrawRect(box,Ink);
            GameHUD.DrawRect(new Rect(box.x,box.y,4,box.height),Amber);
            big ??= new GUIStyle(label){fontSize=24,alignment=TextAnchor.MiddleLeft};
            small ??= new GUIStyle(label){fontSize=12,wordWrap=false,alignment=TextAnchor.MiddleLeft};
            big.normal.textColor = Color.white;
            string team = SessionManager.Online ? $"   TEAM {HighWater.TeamGot}" : HighWater.Best>0 ? $"   BEST {HighWater.Best}" : "";
            GUI.Label(new Rect(box.x+16,box.y+4,260,30),$"SEASONS  {HighWater.Got(id)}",big);
            small.normal.textColor = new Color(.64f,.71f,.8f);
            GUI.Label(new Rect(box.x+178,box.y+8,110,24),team,small);
            int set = HighWater.Set(id);
            for(int i=0;i<Rooftops.Seasons;i++)
            {
                var c = Rooftops.Colors[i];
                bool have = (set & 1<<i)!=0;
                var pip = new Rect(box.xMax-96+i*17,box.y+13,13,13);
                GameHUD.DrawRect(pip,have?c:new Color(c.r,c.g,c.b,.16f));
                if (!have) GameHUD.DrawOutline(pip,new Color(c.r,c.g,c.b,.7f),1);
            }
            string line;
            if (!HighWater.Active) line = $"{roofs.Left:N0} rooftops. Take one and the flood starts.";
            else
            {
                int s = Mathf.Max(0,Mathf.CeilToInt((t<300?300:t<360?360:390)-t));
                string water = HighWater.Held>0 && t>=30 && t<300 ? $"WATER HELD {HighWater.Held:0} s" : HighWater.Height<0 ? "WATER RISING" : $"WATER {HighWater.Height:0.0} m";
                line = $"{water}  |  {roofs.Left:N0} LEFT  |  {(t<300?"HELICOPTER":t<360?"BOARD IN":"LEAVES IN")} {s/60}:{s%60:00}";
            }
            small.normal.textColor = HighWater.Held>0 ? new Color(.22f,.85f,.75f) : HighWater.Active ? Amber : Color.white;
            GUI.Label(new Rect(box.x+16,box.y+36,box.width-20,20),line,small);
        }
        GUIStyle big, small;
        static readonly Color Green = new Color(.32f,.86f,.46f);

        void Pointer(Camera cam, Vector3 at, string name, Color color, float w, float h)
        {
            var p = cam.WorldToViewportPoint(at);
            float x = p.z>0?p.x:(p.x>.5f?0:1);
            float distance = Vector3.Distance(cam.transform.position,at);
            Banner(Mathf.Clamp(x*w,95,w-95),Mathf.Clamp((1-p.y)*h-46,190,h-130),$"{name}   {distance:0} m",color,184);
        }

        void OnGUI()
        {
            if (GameMenu.Open || GameHUD.MapOpen || !GameHUD.HudVisible || Event.current.type != EventType.Repaint) return;
            var old = GUI.matrix;
            float scale = GameMenu.ScaleGUI(), w = Screen.width/scale, h = Screen.height/scale;
            label ??= new GUIStyle(GUI.skin.label){fontSize=16,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter};
            var cam = Camera.main;
            if (cam && HighWater.Active && cam.transform.position.y < HighWater.Height)
                GameHUD.DrawRect(new Rect(0,0,w,h),new Color(.01f,.21f,.25f,.65f));
            var roofs = HighWater.Roofs;
            if (!roofs || !roofs.Ready) { GUI.matrix = old; return; }
            var id = FloodPlayers.LocalId;
            byte state = HighWater.Status(id);
            float t = HighWater.Elapsed;
            Goal(new Rect(w/2-200,80,400,62), id, t, roofs);
            if (HighWater.Finished)
            {
                Banner(w/2,h*.34f,$"{(state==2?"RESCUED":state==1?"DROWNED":"LEFT BEHIND")}     |     {HighWater.Rescued} / {HighWater.Total} GOT OUT",Amber,460);
                Banner(w/2,h*.34f+38,(state==2?$"YOU KEEP ALL {HighWater.Got(id)}":$"YOU KEEP HALF: {HighWater.Kept(id)} OF {HighWater.Got(id)}")
                    +(HighWater.NewBest?"     NEW BEST":$"     BEST {HighWater.Best}"),HighWater.NewBest?Green:Color.white,460);
                Banner(w/2,h*.34f+76,SessionManager.CanRestart?"[ENTER]   PLAY AGAIN":"WAITING FOR THE HOST TO RESTART",Color.cyan,460);
            }
            else if (state!=0)
                Banner(w/2,150,state==1?"DROWNED   /   SPECTATING":"RESCUED   /   SPECTATING",Color.white);
            else if (HighWater.Wet(id)>0)
                Banner(w/2,h*.64f,$"GRAB A WALL OR ROCKET JUMP    {Mathf.Max(0,2-HighWater.Wet(id)):0.0} s",new Color(1,.38f,.24f));
            else if (HighWater.Active && t<10)
                Banner(w/2,150,"THE FLOOD HAS STARTED   /   STAY ABOVE THE WATER",Color.white,460);
            if (cam && !HighWater.Finished && state==0)
            {
                bool leave = HighWater.Roof!=Vector3.zero;
                if (leave) Pointer(cam,HighWater.Roof + Vector3.up*3,"HELICOPTER",Color.cyan,w,h);
                int n = roofs.Nearest;
                var me = Player.Instance;
                if (n>=0 && t<360 && me && !me.Flying) Pointer(cam,roofs.At(n),Rooftops.Names[Rooftops.Season(n)],Rooftops.Colors[Rooftops.Season(n)],w,h);
            }
            GUI.matrix = old;
        }
    }
}
