using UnityEngine;

namespace AlliantTower
{
    static class SummitGunModel
    {
        static Transform Joint(Transform parent, string name, Vector3 pos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            return t;
        }

        static Transform Part(Transform parent, string name, Vector3 pos, Vector3 scale,
            Material mat, bool solid = false, PrimitiveType type = PrimitiveType.Cube)
        {
            var obj = GameObject.CreatePrimitive(type);
            obj.name = name;
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = pos;
            obj.transform.localScale = scale;
            obj.GetComponent<Renderer>().sharedMaterial = mat;
            if (!solid)
            {
                var collider = obj.GetComponent<Collider>();
                collider.enabled = false;
                Object.Destroy(collider);
            }
            return obj.transform;
        }

        static void Tube(Transform parent, string name, Vector3 center, Vector3 axis,
            float diameter, float length, Material mat)
        {
            var t = Part(parent, name, center, new Vector3(diameter, length / 2, diameter),
                mat, false, PrimitiveType.Cylinder);
            t.localRotation = Quaternion.FromToRotation(Vector3.up, axis);
        }

        public static void Create(Transform parent, out Transform yaw, out Transform pitch,
            out Transform recoil, out Transform muzzle)
        {
            var shader = Shader.Find("Standard");
            Material Paint(byte r, byte g, byte b, float gloss = .25f)
            {
                var mat = new Material(shader) { color = new Color32(r,g,b,255) };
                mat.SetFloat("_Glossiness", gloss);
                return mat;
            }
            var olive = Paint(88,96,58);
            var dark = Paint(51,60,42);
            var steel = Paint(52,55,53,.58f);
            var chrome = Paint(160,166,159,.75f);
            var black = Paint(13,15,14);
            var yellow = Paint(255,183,27);
            var concrete = Paint(145,141,131,.09f);
            var up = Vector3.up;
            var forward = Vector3.forward;
            var right = Vector3.right;

            var pad = Part(parent,"Concrete pad",-.4f * up,new Vector3(10,1,10),concrete,true);
            if (AlliantTower.PlayableArea.Active)
                AlliantTower.PlayableArea.Active.RegisterLanding(pad.GetComponent<Collider>());
            for (int i = 0; i < 32; i++)
            {
                var angle = Quaternion.Euler(0,11.25f*i,0);
                var mark = Part(parent,"Safety perimeter",angle * new Vector3(0,.103f,3.45f),
                    new Vector3(.47f,.008f,.1f),yellow);
                mark.localRotation = angle;
            }

            var bunker = Joint(parent,"Ammunition bunker",new Vector3(5,0,-2));
            Part(bunker,"Magazine",up*.95f,new Vector3(2.9f,3,3.6f),concrete,true);
            Part(bunker,"Roof",up*2.55f,new Vector3(3.3f,.25f,4),dark,true);
            for (int side = -1; side <= 1; side += 2)
            {
                Part(bunker,"Steel door",new Vector3(-1.47f,1.13f,side*.57f),new Vector3(.09f,2.06f,1.11f),olive);
                Part(bunker,"Latch",new Vector3(-1.55f,1,side*.15f),new Vector3(.09f,.36f,.06f),steel);
                var sign = Joint(parent,"Warning",new Vector3(side*2.95f,1.36f,-3.45f));
                sign.localRotation = Quaternion.Euler(0,side*28,0);
                Part(sign,"Post",-.63f*up,new Vector3(.08f,1.27f,.08f),steel);
                Part(sign,"Border",Vector3.zero,new Vector3(.65f,.65f,.05f),black).localRotation = Quaternion.Euler(0,0,45);
                Part(sign,"Caution",-.03f*forward,new Vector3(.58f,.58f,.02f),yellow).localRotation = Quaternion.Euler(0,0,45);
                Part(sign,"Warning stroke",new Vector3(0,.07f,-.045f),new Vector3(.09f,.31f,.02f),black);
                Part(sign,"Warning dot",new Vector3(0,-.18f,-.045f),new Vector3(.09f,.09f,.02f),black);
            }

            for (int i=0; i<4; i++)
            {
                var leg = Joint(parent,"Outrigger",Vector3.zero);
                leg.localRotation = Quaternion.Euler(0,45+i*90,0);
                Part(leg,"Trail",new Vector3(0,.39f,1.75f),new Vector3(.35f,.28f,2.65f),olive)
                    .localRotation = Quaternion.Euler(6,0,0);
                Tube(leg,"Foot",new Vector3(0,.18f,2.95f),up,.69f,.16f,steel);
                Tube(leg,"Jack",new Vector3(0,.43f,2.95f),up,.19f,.48f,dark);
                Tube(leg,"Jack cap",new Vector3(0,.68f,2.95f),up,.22f,.05f,yellow);
            }

            Part(parent,"Plinth",.49f*up,new Vector3(1.52f,.78f,1.52f),dark,true);
            Tube(parent,"Bearing",.79f*up,up,2.25f,.26f,steel);
            yaw = Joint(parent,"Traverse",Vector3.zero);
            Tube(yaw,"Turntable",.98f*up,up,2.12f,.18f,olive);
            for (int i=0; i<12; i++)
                Tube(yaw,"Bolt",Quaternion.Euler(0,30*i,0)*new Vector3(0,1.08f,.96f),up,.08f,.05f,steel);
            pitch = Joint(yaw,"Elevation",1.75f*up);
            recoil = Joint(pitch,"Slide",Vector3.zero);
            for (int side = -1; side <= 1; side += 2)
            {
                Part(yaw,"Cheek",new Vector3(side*.49f,1.44f,0),new Vector3(.22f,.85f,1.1f),olive);
                Tube(pitch,"Trunnion",right*(side*.54f),right,.53f,.39f,dark);
                Tube(pitch,"Axle",right*(side*.75f),right,.29f,.07f,steel);
                Tube(pitch,"Buffer",new Vector3(side*.22f,-.23f,.56f),forward,.18f,2.2f,dark);
                Tube(recoil,"Piston",new Vector3(side*.22f,-.23f,1.79f),forward,.105f,1.38f,chrome);
            }
            Part(recoil,"Breech",new Vector3(0,0,-.49f),new Vector3(.68f,.61f,1.29f),olive);
            Tube(recoil,"Breech block",-1.15f*forward,forward,.5f,.14f,steel);
            Tube(recoil,"Jacket",forward*.85f,forward,.47f,1.7f,olive);
            Tube(recoil,"Barrel",forward*3.25f,forward,.32f,3.4f,dark);
            Tube(recoil,"Clamp",forward*2.4f,forward,.44f,.18f,olive);
            Tube(recoil,"Band",forward*4.74f,forward,.33f,.12f,yellow);
            Tube(recoil,"Brake",forward*5.13f,forward,.48f,.54f,steel);
            Tube(recoil,"Bore",forward*5.4f,forward,.29f,.01f,black);
            for (int i=0; i<3; i++)
                Part(recoil,"Vent",forward*(4.98f+i*.14f),new Vector3(.482f,.18f,.08f),black);
            muzzle = Joint(recoil,"Muzzle",forward*5.4f);
        }
    }
}
