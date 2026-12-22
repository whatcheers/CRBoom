using CedarRally;
using UnityEngine;

// Unity -batchmode -quit -projectPath <project> -executeMethod BotAimCheck.Run
public static class BotAimCheck
{
    public static void Run()
    {
        void Check(bool ok, string what) { if (!ok) throw new System.Exception("BotAimCheck failed: " + what); }

        // The same small steps Rocket.Update takes
        float Fly(float seconds) { float d = 0, age = 0; const float dt = .001f; while (age < seconds) { age += dt; d += Mathf.Lerp(40, 120, age / .5f) * dt; } return d; }
        foreach (float t in new[] { .1f, .3f, .5f, 1f, 2f })
        {
            Check(Mathf.Abs(BotAim.Flown(t) - Fly(t)) < .3f, $"flown in {t} s: {BotAim.Flown(t)} against {Fly(t)}");
            Check(Mathf.Abs(BotAim.TimeTo(BotAim.Flown(t)) - t) < .001f, $"time to the distance flown in {t} s");
        }
        foreach (var speed in new[] { Vector3.zero, new Vector3(6, 0, 0), new Vector3(-4, 0, 4), new Vector3(3, 12, 0) })
        {
            bool air = speed.y > 0;
            Vector3 at = new(5, 1, 60), meet = BotAim.Lead(Vector3.zero, at, speed, air, out float t);
            Vector3 there = at + speed * t + (air ? Physics.gravity * (.5f * t * t) : Vector3.zero);
            Check(Vector3.Distance(meet, there) < .2f && Mathf.Abs(BotAim.Flown(t) - meet.magnitude) < .5f, $"rocket and target meet at speed {speed}");
        }
        Debug.Log("BotAimCheck PASS");
    }
}
