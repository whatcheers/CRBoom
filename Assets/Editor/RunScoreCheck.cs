using CedarRally;
using UnityEngine;

// Unity -batchmode -quit -projectPath <project> -executeMethod RunScoreCheck.Run
public static class RunScoreCheck
{
    const float Dt = .02f;

    public static void Run()
    {
        void Check(bool ok, string what) { if (!ok) throw new System.Exception("RunScoreCheck failed: " + what); }
        bool Near(float a, float b, float within = .6f) => Mathf.Abs(a - b) <= within;
        RunScore.Sample At(float x, float y) => new() { at = new Vector3(x, y, 0) };
        RunScore.Sample Stand(float x = 0, int jumps = 0) { var s = At(x, 1); s.standing = true; s.jumps = jumps; return s; }
        RunScore.Sample Air(float x, float y, int jumps = 1) { var s = At(x, y); s.airborne = true; s.jumps = jumps; return s; }
        RunScore Jumped()
        {
            var r = new RunScore();
            r.Step(Stand(), Dt);
            r.Step(Air(0, 1), Dt);
            r.Step(Air(4, 6), Dt);
            r.Step(Air(8, 11), Dt);
            r.Step(Air(8, 6), Dt);                                                // on the way down
            return r;
        }

        // Walking scores nothing
        var run = new RunScore();
        for (int i = 0; i < 20; i++) run.Step(Stand(i * .1f), Dt);
        Check(!run.Active && run.Ended == RunScore.Result.None, "walking is not a run");

        // 10 m up at 10, 8 m along at 5, one rocket jump at 100
        run = Jumped();
        Check(run.Active && Near(run.Points, 240) && run.Multiplier == 1, $"jump gives 240 x 1, got {run.Points} x {run.Multiplier}");
        run.Step(Stand(8, 1), Dt);
        Check(!run.Active && run.Ended == RunScore.Result.Banked && run.EndedWith == 240 && run.Best == 240 && run.NewBest, "clean landing banks it all");

        // Splat, water, being put back by the game
        run = Jumped(); run.Best = 50;
        var end = At(8, 1); end.splatted = true; end.jumps = 1;
        run.Step(end, Dt);
        Check(run.Ended == RunScore.Result.Lost && run.EndedWith == 240 && run.Best == 50 && !run.NewBest, "splat loses it all");
        run = Jumped();
        end = Air(8, 10); end.wet = true;
        run.Step(end, Dt);
        Check(run.Ended == RunScore.Result.Lost, "the river loses it all");
        run = Jumped();
        run.Step(Stand(90, 1), Dt);
        Check(run.Ended == RunScore.Result.Lost && run.Best == 0, "being put back does not bank");
        run = Jumped();
        end = At(60, 1); end.rising = true; end.jumps = 1;
        run.Step(end, Dt);
        Check(run.Ended == RunScore.Result.Lost, "getting up far away does not bank");

        // Getting up banks half, even when lifted onto rubble
        run = Jumped();
        end = At(9, 30); end.rising = end.standing = true; end.jumps = 1;
        run.Step(end, Dt);
        Check(run.Ended == RunScore.Result.Rough && run.EndedWith == 120, "crash landing banks half, without the lift");

        // Flying camera or a car ends it without a word
        run = Jumped();
        end = At(8, 11); end.off = true;
        run.Step(end, Dt);
        Check(!run.Active && run.Ended == RunScore.Result.None, "the flying camera cancels");

        // The same trick again: half, and no multiplier
        run = Jumped();
        run.Step(Air(8, 11, 2), Dt);
        Check(Near(run.Points, 290) && run.Multiplier == 1 && !run.LastWasNew, "repeat is worth half");
        run.Step(Air(8, 11, 3), Dt);
        Check(Near(run.Points, 315) && run.Multiplier == 1, "third is worth a quarter");

        // Latch to a still wall, then it falls: RODE IT DOWN
        RunScore.Sample Held(int piece, bool riding) { var s = Air(8, 11); s.airborne = s.riding = riding; s.latched = true; s.piece = piece; return s; }
        run = Jumped();
        run.Step(Held(7, false), Dt);
        Check(run.LastTrick == RunScore.Latch && run.Multiplier == 2, "latch is the second trick");
        for (int i = 0; i < 60; i++) run.Step(Held(7, false), Dt);
        Check(run.Multiplier == 2 && !run.Draining, "no drain at first");
        for (int i = 0; i < 65; i++) run.Step(Held(7, false), Dt);
        Check(run.Draining && Near(run.Multiplier, 1.5f, .06f), $"drains to about 1.5, got {run.Multiplier}");
        for (int i = 0; i < 500; i++) run.Step(Held(7, false), Dt);
        Check(run.Multiplier == 1, "never below 1");
        for (int i = 0; i < 20; i++) run.Step(Held(8, true), Dt);                 // the wall broke, and the hands moved to a fragment
        Check(run.LastTrick == RunScore.RideDown && run.Multiplier == 2 && !run.Draining, "riding the wall down");

        // Straight onto another flying piece
        run.Step(Air(8, 11), Dt);
        for (int i = 0; i < 20; i++) run.Step(Held(9, true), Dt);
        Check(run.LastTrick == RunScore.Swap && run.Multiplier == 3, "piece to piece");
        run = Jumped();
        for (int i = 0; i < 20; i++) run.Step(Held(9, true), Dt);
        Check(run.LastTrick == RunScore.Catch && run.Multiplier == 2, "caught out of the air");

        // Buildings: only what falls during the run, up to a limit
        run = new RunScore();
        var s0 = Stand(); s0.broken = 1000; run.Step(s0, Dt);
        var s1 = Air(0, 1, 0); s1.broken = 1039; run.Step(s1, Dt);
        Check(Near(run.Points, 195), $"39 pieces, got {run.Points}");
        s1.broken = 9000; run.Step(s1, Dt);
        Check(Near(run.Points, 2300) && run.LastTrick == RunScore.Demolition, $"capped at 400 pieces, got {run.Points}");

        // A Season taken on the way past
        run = Jumped();
        var grab = Air(8, 6); grab.grabs = 1; run.Step(grab, Dt);
        Check(run.LastTrick == RunScore.Grab && run.Multiplier == 2 && Near(run.Points, 440), "a Season in mid-run is a trick");

        // A stumble says nothing, and a new run starts clean
        run = new RunScore();
        run.Step(Stand(), Dt); run.Step(Air(0, 1.5f, 0), Dt); run.Step(Stand(), Dt);
        Check(run.Ended == RunScore.Result.None, "stumbles are ignored");
        run = Jumped(); run.Step(Stand(8, 1), Dt); run.Step(Air(8, 2, 2), Dt);
        Check(run.Active && Near(run.Points, 110) && run.LastWasNew, "the next run starts from nothing");

        Debug.Log("RunScoreCheck PASS");
    }
}
