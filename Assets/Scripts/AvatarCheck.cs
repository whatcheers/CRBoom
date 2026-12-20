using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace CedarRally
{
    // Opt-in standalone test on a level platform above downtown.
    public sealed class AvatarCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            if (System.Environment.GetCommandLineArgs().Contains("-avatarCheck"))
                new GameObject("Avatar verification").AddComponent<AvatarCheck>();
        }

        bool failed;
        void Check(bool ok, string note)
        {
            failed |= !ok;
            Debug.Log("AvatarCheck " + (ok ? "PASS " : "FAIL ") + note);
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            Application.logMessageReceived += Log;
            yield return new WaitForSecondsRealtime(1);
            var p = Player.Instance;
            p.keyboard = false;
            var w = p.GetComponent<PlayerWalk>();
            var rig = p.GetComponentInChildren<Animator>();
            Check(rig && rig.isHuman, "humanoid");
            var origin = p.Position + Vector3.up * 300;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = origin - Vector3.up * .5f;
            floor.transform.localScale = new Vector3(80,1,80);
            Physics.SyncTransforms();
            p.transform.rotation = Quaternion.identity;
            p.GetComponent<PlayerCamera>().Face(0);
            foreach (int rate in new[]{30,60,120})
            {
                Time.captureFramerate = rate;
                w.Place(origin + Vector3.up * .05f, Vector3.zero);
                for (int i=0;i<rate/2;i++) yield return null;
                Check(w.Grounded, "floor " + rate);
                if (rate==30)
                {
                    Capture(p,"front",Vector3.forward);
                    Capture(p,"side",Vector3.right);
                    Capture(p,"back",Vector3.back);
                }
                var start = p.Position;
                w.move = Vector2.up;
                for (int i=0;i<rate;i++)
                {
                    yield return null;
                    if (rate==30 && i==20) Capture(p,"walk",Vector3.right);
                }
                float distance = Vector3.Distance(start,p.Position);
                Check(distance > 1.5f && distance < 2.1f, $"walk {distance} at {rate}");
                start = p.Position;
                w.run = true;
                for (int i=0;i<rate;i++)
                {
                    yield return null;
                    if (rate==30 && i==18) Capture(p,"run",Vector3.right);
                }
                distance = Vector3.Distance(start,p.Position);
                Check(distance > 5 && distance < 6.3f, $"run {distance} at {rate}");
                w.run = false;
                w.move = Vector2.zero;
                w.jump = true;
                float y = p.Position.y, peak = 0;
                for (int i=0;i<rate*3/2;i++)
                {
                    yield return null;
                    peak = Mathf.Max(peak,p.Position.y-y);
                    if (rate==30 && i==12) Capture(p,"jump",Vector3.forward);
                }
                Check(peak > .88f && peak < 1.3f && w.Grounded, $"jump {peak} at {rate}");
            }
            Time.captureFramerate = 30;
            p.GetComponent<Weapons>().Select(Weapon.Rockets);
            for (int i=0;i<15;i++) yield return null;
            Check(p.GetComponent<LauncherPose>().Ready, "launcher ready");
            Capture(p,"aim",new Vector3(-.8f,0,1).normalized);
            w.move = Vector2.left;
            var before = p.Position;
            for (int i=0;i<30;i++) yield return null;
            Check(p.Position.x < before.x - 1.4f, "strafe");
            w.move = Vector2.down;
            before = p.Position;
            for (int i=0;i<30;i++) yield return null;
            Check(p.Position.z < before.z - 1.4f, "backpedal");
            w.move = Vector2.zero;
            p.Knock(new Vector3(1,3,2),true);
            Check(p.Now == Player.State.Down,"knockdown");
            for (int i=0;i<300 && p.Now==Player.State.Down;i++) yield return null;
            Check(p.Now==Player.State.OnFoot,"recovery");
            Debug.Log("AvatarCheck complete " + (failed ? "FAIL" : "PASS"));
            Application.Quit(failed ? 1 : 0);
        }

        void Log(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error) failed = true;
        }

        static void Capture(Player p,string label,Vector3 direction)
        {
            var camera = new GameObject("Portrait").AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 1.15f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.72f,.75f,.8f);
            camera.farClipPlane = 6;
            var target = p.transform.position + Vector3.up*.9f;
            camera.transform.position = target + p.transform.rotation*direction*4;
            camera.transform.LookAt(target);
            var previous = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(640,800,24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(640,800,TextureFormat.RGB24,false);
            tex.ReadPixels(new Rect(0,0,640,800),0,0);
            File.WriteAllBytes(Path.Combine(Application.dataPath,"..","avatar-"+label+".png"),tex.EncodeToPNG());
            RenderTexture.active = previous;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            Destroy(tex);
            Destroy(camera.gameObject);
        }
    }
}
