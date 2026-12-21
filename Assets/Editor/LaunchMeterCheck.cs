using CedarRally;
using UnityEngine;

// Unity -batchmode -quit -projectPath <project> -executeMethod LaunchMeterCheck.Run
public static class LaunchMeterCheck
{
    public static void Run()
    {
        void Check(bool ok, string message)
        {
            if (!ok) throw new System.Exception("LaunchMeterCheck failed: " + message);
        }

        bool Approx(float a, float b, float eps = 0.01f) => Mathf.Abs(a - b) <= eps;

        const float dt = 0.02f;
        var meter = new LaunchMeter();

        // 1. Normal walking/jumping does not start a launch.
        meter.Step(new Vector3(0, 1, 0), false, false, false, false, dt);
        meter.Step(new Vector3(2, 2.5f, 0), false, false, false, false, dt);
        meter.Step(new Vector3(4, 1, 0), false, false, false, false, dt);
        Check(!meter.Active && !meter.HasLaunch && Approx(meter.BestHeight, 0) && Approx(meter.BestDistance, 0),
            "normal walk/jump must not trigger launch");

        // 2. Rocket jump records peak height & horizontal distance, holds apex on descent, commits on landing.
        meter.Step(new Vector3(0, 1, 0), false, false, false, false, dt);
        meter.Step(new Vector3(0.5f, 3f, 0), true, false, true, false, dt);
        Check(meter.Active && meter.Airborne, "rocket jump starts active airborne launch");
        Check(Approx(meter.Height, 2f) && Approx(meter.Distance, 0.5f), "launch measures from pre-launch origin");
        Check(!meter.NewBestHeight && !meter.NewBestDistance, "first launch does not flag NewBest before a prior record exists");

        meter.Step(new Vector3(2f, 7f, 1.5f), true, false, true, false, dt);
        meter.Step(new Vector3(4f, 11f, 3f), true, false, true, false, dt);
        Check(Approx(meter.Height, 10f) && Approx(meter.Distance, 5f), "tracks peak height and 2D distance");

        // Descend while still rocket-jumping: apex holds.
        meter.Step(new Vector3(5f, 8.5f, 5.5f), true, false, true, false, dt);
        meter.Step(new Vector3(6f, 6f, 8f), true, false, true, false, dt);
        Check(Approx(meter.Height, 10f) && Approx(meter.Distance, 10f), "holds peak height while distance continues growing");

        // Landing incorporates final ground point before finishing.
        meter.Step(new Vector3(7.5f, 3.5f, 10f), true, false, true, false, dt);
        meter.Step(new Vector3(9f, 1f, 12f), false, false, false, false, dt);
        Check(!meter.Active && !meter.Airborne && meter.HasLaunch, "rocket jump finishes cleanly on landing");
        Check(Approx(meter.Height, 10f) && Approx(meter.Distance, 15f), "final landing point counted for distance");
        Check(Approx(meter.BestHeight, 10f) && Approx(meter.BestDistance, 15f), "first launch sets high scores");
        Check(!meter.NewBest, "first launch does not trigger NewBest");

        // 3. Rocket jump chained into ragdoll tumble continues the same launch without resetting origin.
        meter.Step(new Vector3(10, 1, 10), false, false, false, false, dt);
        meter.Step(new Vector3(11, 5, 10), true, false, true, false, dt);
        meter.Step(new Vector3(12, 10, 12), false, true, true, false, dt); // press T mid-air
        meter.Step(new Vector3(13, 15, 14), false, true, true, false, dt);
        Check(meter.Active && meter.Airborne, "chained tumble stays active");
        Check(Approx(meter.Height, 14f) && Approx(meter.Distance, 5f), "chained tumble keeps original takeoff point");
        Check(meter.NewBestHeight && !meter.NewBestDistance, "beating prior height sets NewBestHeight only");

        // 4. Ragdoll GetUp() transitioning to OnFoot does NOT credit a sudden StandingRoom pop (+40 m).
        meter.Step(new Vector3(13.5f, 10.5f, 14), false, true, true, false, dt);
        meter.Step(new Vector3(14, 6, 14), false, true, true, false, dt);
        meter.Step(new Vector3(14, 2, 14), false, true, false, false, dt); // lying on ground
        meter.Step(new Vector3(14, 42, 14), false, false, false, false, dt); // StandingRoom pop on GetUp (also > maxStep)
        Check(!meter.Active && meter.HasLaunch, "GetUp finishes launch");
        Check(Approx(meter.Height, 14f) && Approx(meter.BestHeight, 14f), "StandingRoom pop must not add fake height");

        // Also test a small StandingRoom pop (under maxStep, e.g. +3 m) right after prevDown.
        meter.Step(new Vector3(0, 1, 0), false, false, false, false, dt);
        meter.Step(new Vector3(0, 1, 0), false, true, false, false, dt);
        meter.Step(new Vector3(0, 4, 0), false, false, false, false, dt); // +3 m pop on GetUp from rubble
        Check(!meter.Active && Approx(meter.Height, 14f) && Approx(meter.BestHeight, 14f),
            "small StandingRoom pop after prevDown must not add fake height or wipe prior launch");

        // 5. Smaller launch does not shrink high scores or flag NewBest.
        meter.Step(new Vector3(0, 1, 0), false, false, false, false, dt);
        meter.Step(new Vector3(0, 4, 0), true, false, true, false, dt);
        meter.Step(new Vector3(1.5f, 2.5f, 2f), true, false, true, false, dt);
        meter.Step(new Vector3(3, 1, 4), false, false, false, false, dt);
        Check(meter.HasLaunch && Approx(meter.Height, 3f) && Approx(meter.Distance, 5f), "smaller launch updates last launch");
        Check(Approx(meter.BestHeight, 14f) && Approx(meter.BestDistance, 15f), "high scores do not shrink");
        Check(!meter.NewBest, "smaller launch does not flag NewBest");

        // 6. Beating distance sets NewBestDistance and keeps BestHeight intact.
        meter.Step(new Vector3(0, 1, 0), false, false, false, false, dt);
        meter.Step(new Vector3(1, 3, 0), true, false, true, false, dt);
        meter.Step(new Vector3(6, 5, 0), true, false, true, false, dt);
        meter.Step(new Vector3(11, 5, 0), true, false, true, false, dt);
        meter.Step(new Vector3(16, 4, 0), true, false, true, false, dt);
        meter.Step(new Vector3(20, 1, 0), false, false, false, false, dt);
        Check(Approx(meter.Distance, 20f) && Approx(meter.BestDistance, 20f) && meter.NewBestDistance,
            "new distance record tracked and flagged");
        Check(Approx(meter.BestHeight, 14f) && !meter.NewBestHeight, "height record unchanged");

        // 7. Trivial knockdown in place restores prior launch summary.
        meter.Step(new Vector3(0, 1, 0), false, false, false, false, dt);
        meter.Step(new Vector3(0.2f, 1.2f, 0.2f), false, true, false, false, dt);
        meter.Step(new Vector3(0.2f, 1.0f, 0.2f), false, false, false, false, dt);
        Check(!meter.Active && meter.HasLaunch, "trivial knockdown does not erase previous launch");
        Check(Approx(meter.Height, 4f) && Approx(meter.Distance, 20f) && meter.NewBestDistance,
            "trivial knockdown restores previous launch display and flags");

        // 8. Single-frame teleport ends active launch without polluting scores.
        meter.Step(new Vector3(0, 1, 0), false, false, false, false, dt);
        meter.Step(new Vector3(0, 5, 0), true, false, true, false, dt);
        meter.Step(new Vector3(100, 100, 100), true, false, true, false, dt);
        Check(!meter.Active, "teleport ends active launch");
        Check(Approx(meter.BestHeight, 14f) && Approx(meter.BestDistance, 20f), "teleport must not pollute high scores");

        // 9. Invalid states (Flying, InCar, Climbing, Eliminated) end active launch cleanly.
        meter.Step(new Vector3(0, 1, 0), false, false, false, false, dt);
        meter.Step(new Vector3(0, 6, 0), true, false, true, false, dt);
        meter.Step(new Vector3(0, 50, 0), true, false, true, true, dt);
        Check(!meter.Active, "invalid state ends active launch");
        Check(Approx(meter.BestHeight, 14f) && Approx(meter.BestDistance, 20f), "invalid state must not pollute high scores");

        // 10. Reset clears both live state and per-game high scores.
        meter.Reset();
        Check(!meter.Active && !meter.Airborne && !meter.HasLaunch && !meter.NewBest, "Reset clears flags");
        Check(Approx(meter.Height, 0) && Approx(meter.Distance, 0) && Approx(meter.BestHeight, 0) && Approx(meter.BestDistance, 0),
            "Reset clears values and high scores");

        Debug.Log("LaunchMeterCheck PASS");
    }
}
