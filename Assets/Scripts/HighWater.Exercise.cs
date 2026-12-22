using UnityEngine;

namespace CedarRally
{
    public sealed partial class HighWater
    {
        bool exercise;
        int step;
        bool valid = true;
        Vector3 formerRoof;
        float due;
        static bool restarted;
        static int scenario;

        // Opt-in standalone regression. Only the authority changes time and places rigs.
        void Exercise()
        {
            if (!net && restarted && scenario < 2)
            {
                if (step++ == 0)
                {
                    valid = Elapsed < 30 && !Finished && Roof == Vector3.zero && Total == 1;
                    start = SessionManager.Clock - (scenario == 0 ? 100 : 391);
                    due = Time.realtimeSinceStartup + 3;
                    return;
                }
                if (!valid || !Finished || Status(0) != (scenario == 0 ? 1 : 3))
                {
                    Debug.LogError($"HIGH WATER scenario {scenario} failed");
                    Application.Quit(1);
                    return;
                }
                Debug.Log($"HIGH WATER scenario {scenario++} PASS");
                due = float.PositiveInfinity;
                FindAnyObjectByType<SessionManager>().Solo();
                return;
            }
            if (restarted)
            {
                bool clean = Elapsed < 30 && !Finished && Roof == Vector3.zero && Total > 0 && Wet(FloodPlayers.LocalId) == 0;
                Debug.Log("HIGH WATER reset " + (clean ? "PASS" : "FAIL"));
                exercise = false;
                Application.Quit(clean ? 0 : 1);
                return;
            }
            if (replica)
            {
                if (Finished)
                {
                    bool shared = roofs.WasTaken(5) && !roofs.WasTaken(6);
                    Debug.Log("HIGH WATER replica Season taken by the host " + (shared ? "PASS" : "FAIL"));
                    if (!shared) { Application.Quit(1); return; }
                    Debug.Log($"HIGH WATER replica rescued={Rescued}/{Total} at {Roof} water={Height}");
                    restarted = true;
                    due = float.PositiveInfinity;
                }
                return;
            }
            if (Total < (net ? 2 : 1)) return;
            due = Time.realtimeSinceStartup + .55f;
            var walk = Player.Instance.GetComponent<PlayerWalk>();
            var high = walk.transform.position;
            high.y = 90;
            switch (step++)
            {
                case 0:
                    valid &= roofs.Take(roofs.At(5), out int taken) && taken == 5;
                    start = SessionManager.Clock - 100;
                    walk.Place(new Vector3(high.x, 0, high.z), Vector3.zero);
                    break;
                case 1:
                    valid &= Wet(0) > 0 && Wet(0) < 2;
                    Debug.Log($"HIGH WATER contact {Wet(0)}");
                    walk.Place(high, Vector3.zero);
                    break;
                case 2:
                    valid &= Wet(0) == 0 && Status(0) == 0;
                    Debug.Log($"HIGH WATER escaped wet={Wet(0)}");
                    start = SessionManager.Clock - 301;
                    walk.Place(high, Vector3.zero);
                    break;
                case 3:
                    if (Roof == Vector3.zero) { Debug.LogError("HIGH WATER no rescue"); Application.Quit(1); return; }
                    formerRoof = Roof;
                    Debug.Log("HIGH WATER collapse applied=" + (valid &= world.CollapseForExercise(target)));
                    walk.Place(high, Vector3.zero);
                    break;
                case 4:
                    valid &= Roof != formerRoof && Roof != Vector3.zero;
                    Debug.Log("HIGH WATER relocated=" + (Roof != formerRoof && Roof != Vector3.zero));
                    start = SessionManager.Clock - 361;
                    walk.Place(Roof + Vector3.up, Vector3.zero);
                    due += 3;
                    break;
                default:
                    if (!valid || !Finished || Rescued != 1 || Status(0) != 2)
                    {
                        Debug.LogError("HIGH WATER exercise failed");
                        Application.Quit(1);
                        return;
                    }
                    Debug.Log($"HIGH WATER exercise PASS at {Roof} water={Height}");
                    restarted = true;
                    due = float.PositiveInfinity;
                    var session = FindAnyObjectByType<SessionManager>();
                    if (net) session.TriggerRestart();
                    else session.Solo();
                    break;
            }
        }

    }
}
