using UnityEngine;

namespace CedarRally.EditorTests
{
    public static class PlayerCommandChecks
    {
        public static void Run()
        {
            void Check(bool ok, string message)
            {
                if (!ok) throw new System.InvalidOperationException("PlayerCommandChecks failed at " + message);
            }

            var a = new PlayerCommandBuffer();
            var b = new PlayerCommandBuffer();
            var press = new PlayerCommand
            {
                Sequence = uint.MaxValue, Jump = true, Fire = true, Detonate = true, Use = true,
                Tumble = true, ToggleFly = true, Rockets = true, LookDelta = Vector2.right
            };
            Check(a.Push(press, 0), "first command");
            Check(!a.Push(press, .01f), "duplicate");
            var next = new PlayerCommand
            {
                Sequence = 0, Move = Vector2.up, Run = true, Climb = true, Zoom = true,
                Charges = true, LookDelta = Vector2.up, Lift = -1
            };
            Check(a.Push(next, .02f), "sequence wrap");
            Check(!a.Push(press, .03f), "late packet");
            Check(!b.Take(.04f).Fire && b.Take(.04f).Move == Vector2.zero, "separate controls");
            var merged = a.Take(.04f);
            Check(merged.Jump && merged.Fire && merged.Detonate && merged.Use && merged.ToggleFly &&
                  merged.Tumble && merged.LookDelta == Vector2.one, "button edges retained");
            Check(merged.Charges && !merged.Rockets && merged.Sequence == 0, "latest weapon wins");
            var held = a.Take(.06f);
            Check(!held.Jump && !held.Fire && !held.Detonate && !held.Use && !held.ToggleFly &&
                  !held.Tumble && !held.Charges && held.LookDelta == Vector2.zero, "no edge replay");
            Check(held.Move == Vector2.up && held.Run && held.Climb && held.Zoom && held.Lift == -1, "held inputs");
            Check(a.Take(.5f).Move == Vector2.zero, "stale movement stopped");
            a.Clear();
            Check(a.Push(press, 1), "new connection");
            Check(!a.Take(2).Fire, "stale action dropped");
            Debug.Log("PlayerCommandChecks PASS");
        }
    }
}
