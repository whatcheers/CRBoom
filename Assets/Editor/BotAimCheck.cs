using CedarRally;
using UnityEngine;
using System.Reflection;

// Unity -batchmode -quit -projectPath <project> -executeMethod BotAimCheck.Run
public static class BotAimCheck
{
    public static void Run()
    {
        void Check(bool ok, string what) { if (!ok) throw new System.Exception("BotAimCheck failed: " + what); }

        foreach (float t in new[] { .1f, .3f, .5f, 1f, 2f, 4f })
        {
            Check(Mathf.Abs(BotAim.Flown(t) - 375 * t) < .001f, $"flown in {t} s");
            Check(Mathf.Abs(BotAim.TimeTo(BotAim.Flown(t)) - t) < .001f, $"time to the distance flown in {t} s");
        }
        foreach (var speed in new[] { Vector3.zero, new Vector3(6, 0, 0), new Vector3(-4, 0, 4), new Vector3(3, 12, 0) })
        {
            bool air = speed.y > 0;
            Vector3 at = new(5, 1, 900), aim = BotAim.Lead(Vector3.zero, at, speed, air, out float t);
            Vector3 there = at + speed * t + (air ? Physics.gravity * (.5f * t * t) : Vector3.zero);
            Check(Vector3.Distance(Rocket.Displacement(aim.normalized, t), there) < .01f, $"intercept at speed {speed}");
        }

        var advance = typeof(Rocket).GetMethod("Advance", BindingFlags.Instance | BindingFlags.NonPublic);
        var origin = Vector3.up * 2000;
        var wall = new GameObject("Thin wall");
        Rocket shot = null;
        void ResetShot()
        {
            if (shot) Object.DestroyImmediate(shot.gameObject);
            shot = new GameObject("Shot").AddComponent<Rocket>();
            shot.transform.position = origin - Vector3.forward * Rocket.Nose;
        }
        bool Step(float dt, out Vector3 blast)
        {
            object[] args = { dt, null };
            bool hit = (bool)advance.Invoke(shot, args);
            blast = (Vector3)args[1];
            return hit;
        }
        Vector3 Nose() => shot.transform.position + shot.transform.forward * Rocket.Nose;
        try
        {
            ResetShot();
            Check(!Step(.37f, out _) && !Step(.63f, out _), "open flight");
            Check(Vector3.Distance(Nose(), origin + Vector3.forward * 375 + Physics.gravity * .5f) < .002f, "one second drop");
            Check(Vector3.Distance(shot.transform.forward, (Vector3.forward * 375 + Physics.gravity).normalized) < .0001f, "tangent");
            Check(!Step(4, out _) && Vector3.Distance(Nose(), origin + Vector3.forward * 1500 + Physics.gravity * 8) < .002f, "range cap");

            wall.transform.position = origin + Vector3.forward * 375 + Physics.gravity * .5f;
            wall.AddComponent<BoxCollider>().size = new Vector3(2, 1, .02f);
            Physics.SyncTransforms();
            ResetShot();
            Check(Step(1.2f, out var impact) && Mathf.Abs(impact.z - (374.99f - Rocket.StandOff)) < .005f, "thin wall");
            ResetShot();
            shot.Fuse = 374;
            Check(Step(1.2f, out var fuse) && Mathf.Abs(fuse.z - (374 - Rocket.StandOff)) < .005f, "fuse before wall");
        }
        finally
        {
            if (shot) Object.DestroyImmediate(shot.gameObject);
            Object.DestroyImmediate(wall);
        }
        Debug.Log("BotAimCheck PASS");
    }
}
