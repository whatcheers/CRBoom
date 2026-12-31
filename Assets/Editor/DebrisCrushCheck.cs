using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using AlliantTower;
using CedarRally;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Unity -batchmode -quit -projectPath <project> -executeMethod DebrisCrushCheck.Run
public static class DebrisCrushCheck
{
    const string ModelPath = "Assets/Player/BlueSuit.fbx";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);

        void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("DebrisCrushCheck failed: " + message);
        }

        SimulationMode prevSim = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;

        GameObject matchHost = null;
        GameObject debrisHost = null;
        GameObject playerGo = null;
        GameObject flyGo = null;

        try
        {
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>().FirstOrDefault();
            Check(modelAsset != null && avatar != null && avatar.isValid && avatar.isHuman,
                "BlueSuit model or valid humanoid avatar missing");

            playerGo = UnityEngine.Object.Instantiate(modelAsset);
            playerGo.name = "Crush test player";
            playerGo.layer = Player.Layer;
            playerGo.transform.position = Vector3.zero;

            if (!playerGo.TryGetComponent(out Animator animator)) animator = playerGo.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;
            foreach (var skin in playerGo.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.updateWhenOffscreen = true;

            var cc = playerGo.AddComponent<CharacterController>();
            cc.height = PlayerWalk.Height;
            cc.radius = PlayerWalk.Radius;
            cc.center = Vector3.up * (PlayerWalk.Height / 2f + cc.skinWidth);
            cc.stepOffset = 0.45f;
            cc.slopeLimit = 50f;
            cc.minMoveDistance = 0f;

            var walk = playerGo.AddComponent<PlayerWalk>();
            var ragdoll = playerGo.AddComponent<PlayerRagdoll>();
            var cam = playerGo.AddComponent<PlayerCamera>();
            var player = playerGo.AddComponent<Player>();
            var weapons = playerGo.AddComponent<Weapons>();
            player.keyboard = false;

            flyGo = new GameObject("Test FlyCamera");
            var fly = flyGo.AddComponent<FlyCamera>();
            var camGo = new GameObject("Test Camera");
            camGo.transform.SetParent(flyGo.transform, false);
            camGo.AddComponent<Camera>();
            player.fly = fly;

            typeof(PlayerWalk).GetMethod("Awake", Private).Invoke(walk, null);
            typeof(PlayerRagdoll).GetMethod("Awake", Private).Invoke(ragdoll, null);
            typeof(PlayerCamera).GetMethod("Awake", Private).Invoke(cam, null);
            typeof(Player).GetMethod("Awake", Private).Invoke(player, null);
            typeof(Weapons).GetMethod("Awake", Private).Invoke(weapons, null);
            typeof(Player).GetProperty("Loadout", BindingFlags.Instance | BindingFlags.Public).SetValue(player, weapons);
            typeof(Player).GetField("cars", Private).SetValue(player, Array.Empty<RallyCar>());

            matchHost = new GameObject("Test Match");
            var match = matchHost.AddComponent<Match>();
            typeof(Match).GetMethod("Initialize", Private).Invoke(match, new object[] { null });

            debrisHost = new GameObject("Test DebrisManager");
            var debris = debrisHost.AddComponent<DebrisManager>();
            typeof(DebrisManager).GetMethod("Awake", Private).Invoke(debris, null);

            var ragdollTick = (Action)typeof(PlayerRagdoll).GetMethod("FixedUpdate", Private).CreateDelegate(typeof(Action), ragdoll);
            var walkTick = (Action<float>)typeof(PlayerWalk).GetMethod("Walk", Private).CreateDelegate(typeof(Action<float>), walk);
            var poseSplatted = (Action<float>)typeof(PlayerWalk).GetMethod("PoseSplatted", Private).CreateDelegate(typeof(Action<float>), walk);
            var tickSplat = (Action<float>)typeof(Player).GetMethod("TickSplat", Private).CreateDelegate(typeof(Action<float>), player);
            var resetSplatPose = typeof(PlayerWalk).GetMethod("ResetSplatPose", Private);
            var armature = (Transform)typeof(PlayerWalk).GetField("armature", Private).GetValue(walk);
            var armatureRestScale = (Vector3)typeof(PlayerWalk).GetField("armatureRestScale", Private).GetValue(walk);
            var armatureUpAxis = (Vector3)typeof(PlayerWalk).GetField("armatureUpAxis", Private).GetValue(walk);

            var matchPeople = (IDictionary)typeof(Match).GetField("people", Private).GetValue(match);
            var matchOnField = typeof(Match).GetField("on", Private);
            var matchKillsField = typeof(Match).GetField("kills", Private);
            var beginFlightMethod = typeof(DebrisManager).GetMethod("BeginFlight", Private);
            var advanceFlightsMethod = typeof(DebrisManager).GetMethod("AdvanceFlights", Private);

            float AxisComponent(Vector3 v, Vector3 axis) => v.x * axis.x + v.y * axis.y + v.z * axis.z;

            void ResetPlayer(float health = Match.FullHealth, bool clearKills = false, bool matchActive = false)
            {
                if (player.Now == Player.State.Down || ragdoll.Rising) ragdoll.ResetStanding();
                if (player.Now == Player.State.Splatted)
                {
                    resetSplatPose.Invoke(walk, null);
                    typeof(Player).GetMethod("StopFallScream", Private).Invoke(player, null);
                    typeof(Player).GetField("splatElapsed", Private).SetValue(player, 0f);
                }
                typeof(Player).GetProperty("Now", BindingFlags.Instance | BindingFlags.Public).SetValue(player, Player.State.OnFoot);
                playerGo.transform.rotation = Quaternion.identity;
                walk.Place(Vector3.zero, Vector3.zero, Vector3.zero);
                Physics.SyncTransforms();

                var fighter = new Match.Fighter { id = player.PlayerId, health = health, multiplier = 1, back = 0, safe = 0 };
                matchPeople[player.PlayerId] = fighter;
                matchOnField.SetValue(match, matchActive);
                if (clearKills) ((IList)matchKillsField.GetValue(match)).Clear();
            }

            Piece MakePiece(string name, Vector3 pos, Vector3 size, bool broken, bool resting, bool isFragment, bool withBody, Vector3 vel)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = name;
                go.transform.position = pos;
                go.transform.localScale = Vector3.one;
                var box = go.GetComponent<BoxCollider>();
                box.size = size;
                go.transform.localScale = Vector3.one;
                var piece = go.AddComponent<Piece>();
                typeof(Piece).GetMethod("Awake", Private).Invoke(piece, null);
                piece.IsFragment = isFragment;
                if (broken) typeof(Piece).GetProperty("IsBroken", BindingFlags.Instance | BindingFlags.Public).SetValue(piece, true);
                typeof(Piece).GetProperty("Resting", BindingFlags.Instance | BindingFlags.Public).SetValue(piece, resting);
                if (withBody)
                {
                    var rb = go.AddComponent<Rigidbody>();
                    float mass = Mathf.Clamp(size.x * size.y * size.z * 300f, isFragment ? 40f : 200f, 10000f);
                    rb.mass = mass;
                    rb.useGravity = true;
                    rb.isKinematic = resting;
                    rb.linearVelocity = vel;
                    typeof(Piece).GetProperty("Body", BindingFlags.Instance | BindingFlags.Public).SetValue(piece, rb);
                }
                Physics.SyncTransforms();
                return piece;
            }

            // Static floor at y = 0
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "CityStreet";
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(200f, 1f, 200f);
            Physics.SyncTransforms();

            void StepPhysics(int ticks, float dt = 0.02f, bool tickWalk = false)
            {
                for (int i = 0; i < ticks; i++)
                {
                    if (tickWalk && player.Now == Player.State.OnFoot) walkTick(dt);
                    ragdollTick();
                    Physics.Simulate(dt);
                    if (player.Now == Player.State.Splatted) break;
                }
            }

            // 1. Large broken Piece (3 x 0.4 x 3m, ~1080 kg) dropped from y = 6m directly onto standing player
            ResetPlayer(Match.FullHealth, clearKills: true, matchActive: false);
            var slab1 = MakePiece("LargeSlab1", new Vector3(0f, 6f, 0f), new Vector3(3f, 0.4f, 3f), broken: true, resting: false, isFragment: false, withBody: true, vel: Vector3.zero);
            StepPhysics(120);
            Check(player.Now == Player.State.Splatted && player.Splatted, $"[1] expected Splatted, got {player.Now}");
            poseSplatted(0.25f);
            float flatFactor = AxisComponent(armature.localScale, armatureUpAxis) / AxisComponent(armatureRestScale, armatureUpAxis);
            Vector3 horizMask = Vector3.one - armatureUpAxis;
            float wideFactor = AxisComponent(armature.localScale, horizMask) / AxisComponent(armatureRestScale, horizMask);
            Check(flatFactor < 0.1f, $"[1] expected flat armature < 0.1, got {flatFactor:F3}");
            Check(wideFactor > 1.3f, $"[1] expected wide armature > 1.3, got {wideFactor:F2}");
            var f1 = Match.Of(player.PlayerId);
            Check(Mathf.Approximately(f1.health, 50f) && !Match.Dead(player.PlayerId), $"[1] expected health=50 alive, got health={f1.health} dead={Match.Dead(player.PlayerId)}");
            for (int i = 0; i < 105; i++) tickSplat(0.05f);
            Check(player.Now == Player.State.OnFoot, $"[1] expected recovery to OnFoot after 5s, got {player.Now}");
            UnityEngine.Object.DestroyImmediate(slab1.gameObject);
            Debug.Log($"DebrisCrushCheck [1/9] large overhead crush OK (flat={flatFactor:F3}, wide={wideFactor:F2}, hp={f1.health})");

            // 2. Second large chunk dropped onto same player at 50 HP -> 0 HP, Dead, Cause.Buried, stays Splatted
            ResetPlayer(50f, clearKills: true, matchActive: false);
            var slab2 = MakePiece("LargeSlab2", new Vector3(0f, 6f, 0f), new Vector3(3f, 0.4f, 3f), broken: true, resting: false, isFragment: false, withBody: true, vel: Vector3.zero);
            StepPhysics(120);
            var f2 = Match.Of(player.PlayerId);
            Check(player.Now == Player.State.Splatted && Mathf.Approximately(f2.health, 0f) && Match.Dead(player.PlayerId),
                $"[2] expected dead & Splatted at 0 hp, got now={player.Now} hp={f2.health} dead={Match.Dead(player.PlayerId)}");
            Check(Match.Kills.Count > 0 && Match.Kills[Match.Kills.Count - 1].cause == Match.Cause.Buried,
                $"[2] expected last kill Cause.Buried, count={Match.Kills.Count}");
            for (int i = 0; i < 120; i++) tickSplat(0.05f);
            Check(player.Now == Player.State.Splatted, "[2] dead player must stay Splatted until respawn");
            UnityEngine.Object.DestroyImmediate(slab2.gameObject);
            Debug.Log("DebrisCrushCheck [2/9] lethal second crush OK");

            // 3. Active Match: large chunk dropped onto 100 HP player -> Splatted, hp 100 -> 50, NOT instant-kill
            ResetPlayer(Match.FullHealth, clearKills: true, matchActive: true);
            var slab3 = MakePiece("LargeSlab3", new Vector3(0f, 6f, 0f), new Vector3(3f, 0.4f, 3f), broken: true, resting: false, isFragment: false, withBody: true, vel: Vector3.zero);
            StepPhysics(120);
            var f3 = Match.Of(player.PlayerId);
            Check(Match.Active && player.Now == Player.State.Splatted && Mathf.Approximately(f3.health, 50f) && !Match.Dead(player.PlayerId),
                $"[3] active match crush must deal 50 not kill (now={player.Now}, hp={f3.health}, dead={Match.Dead(player.PlayerId)})");
            UnityEngine.Object.DestroyImmediate(slab3.gameObject);
            Debug.Log("DebrisCrushCheck [3/9] active match non-instant-kill OK");

            // 4. Walking against resting large rubble and slowly sliding dynamic rubble -> OnFoot, hp 100
            ResetPlayer(Match.FullHealth, clearKills: true, matchActive: false);
            var restingRubble = MakePiece("RestingRubble", new Vector3(0f, 0.6f, 1.0f), new Vector3(2.5f, 1.2f, 2.5f), broken: true, resting: true, isFragment: false, withBody: false, vel: Vector3.zero);
            var slowRubble = MakePiece("SlowRubble", new Vector3(-1.4f, 1.0f, 0f), new Vector3(2.5f, 0.6f, 2.5f), broken: true, resting: false, isFragment: false, withBody: true, vel: new Vector3(1.5f, -0.5f, 0f));
            slowRubble.Body.useGravity = false;
            walk.move = Vector2.up;
            StepPhysics(60, tickWalk: true);
            walk.move = Vector2.zero;
            var f4 = Match.Of(player.PlayerId);
            Check(player.Now == Player.State.OnFoot && Mathf.Approximately(f4.health, 100f),
                $"[4] resting/slow rubble must allow walking (now={player.Now}, hp={f4.health})");
            UnityEngine.Object.DestroyImmediate(restingRubble.gameObject);
            UnityEngine.Object.DestroyImmediate(slowRubble.gameObject);
            Debug.Log("DebrisCrushCheck [4/9] resting & slow rubble walk-through OK");

            // 5. Small falling wall fragment (1.0 x 0.8 x 0.3m, ~72 kg) dropped straight down from y = 8m -> never Splatted, hp > 50
            ResetPlayer(Match.FullHealth, clearKills: true, matchActive: false);
            var frag = MakePiece("SmallFrag", new Vector3(0f, 8f, 0f), new Vector3(1.0f, 0.8f, 0.3f), broken: true, resting: false, isFragment: true, withBody: true, vel: Vector3.zero);
            StepPhysics(120);
            var f5 = Match.Of(player.PlayerId);
            Check(player.Now != Player.State.Splatted && f5.health > 50f,
                $"[5] small fragment must not squish (now={player.Now}, hp={f5.health})");
            UnityEngine.Object.DestroyImmediate(frag.gameObject);
            Debug.Log($"DebrisCrushCheck [5/9] small fragment ignored OK (now={player.Now}, hp={f5.health:F1})");

            // 6. Near-miss large slab (2 x 0.4 x 2m) falling straight down 0.75m clear to the side -> OnFoot, hp 100
            ResetPlayer(Match.FullHealth, clearKills: true, matchActive: false);
            var nearMiss = MakePiece("NearMissSlab", new Vector3(1.75f, 6f, 0f), new Vector3(2f, 0.4f, 2f), broken: true, resting: false, isFragment: false, withBody: true, vel: Vector3.zero);
            StepPhysics(120);
            var f6 = Match.Of(player.PlayerId);
            Check(player.Now == Player.State.OnFoot && Mathf.Approximately(f6.health, 100f),
                $"[6] near-miss slab must not squish (now={player.Now}, hp={f6.health})");
            UnityEngine.Object.DestroyImmediate(nearMiss.gameObject);
            Debug.Log("DebrisCrushCheck [6/9] near-miss slab ignored OK");

            // 7. Sideways-launched large chunk (vel = (14, -1, 0)) at chest height -> Down (ragdoll), NOT Splatted
            ResetPlayer(Match.FullHealth, clearKills: true, matchActive: false);
            var sideChunk = MakePiece("SideChunk", new Vector3(-2.0f, 1.1f, 0f), new Vector3(2.2f, 0.6f, 2.2f), broken: true, resting: false, isFragment: false, withBody: true, vel: new Vector3(14f, -1f, 0f));
            sideChunk.Body.useGravity = false;
            StepPhysics(40);
            Check(player.Now == Player.State.Down && !player.Splatted,
                $"[7] sideways chunk should knock Down, not Splatted (now={player.Now})");
            UnityEngine.Object.DestroyImmediate(sideChunk.gameObject);
            Debug.Log("DebrisCrushCheck [7/9] sideways knockback preserved OK");

            // 8. Floor slab collapsing directly below player's feet -> NOT Splatted, hp 100
            ResetPlayer(Match.FullHealth, clearKills: true, matchActive: false);
            var floorSlab = MakePiece("CollapsingFloor", new Vector3(0f, -0.25f, 0f), new Vector3(3f, 0.4f, 3f), broken: true, resting: false, isFragment: false, withBody: true, vel: new Vector3(0f, -8f, 0f));
            floorSlab.Body.useGravity = false;
            StepPhysics(20);
            var f8 = Match.Of(player.PlayerId);
            Check(player.Now != Player.State.Splatted && Mathf.Approximately(f8.health, 100f),
                $"[8] collapsing floor slab beneath feet must not squish (now={player.Now}, hp={f8.health})");
            UnityEngine.Object.DestroyImmediate(floorSlab.gameObject);
            Debug.Log("DebrisCrushCheck [8/9] collapsing floor beneath feet ignored OK");

            // 9. Ballistic DebrisManager flight large chunk (Box disabled, kinematic via BeginFlight) -> Splatted, hp 100 -> 50
            ResetPlayer(Match.FullHealth, clearKills: true, matchActive: false);
            var flightPiece = MakePiece("BallisticSlab", new Vector3(0f, 4.0f, 0f), new Vector3(3f, 0.4f, 3f), broken: true, resting: false, isFragment: false, withBody: true, vel: new Vector3(0f, -10f, 0f));
            beginFlightMethod.Invoke(debris, new object[] { flightPiece });
            Check(!flightPiece.Box.enabled && flightPiece.Body.isKinematic, "[9] BeginFlight must disable Box and make body kinematic");
            for (int i = 0; i < 60; i++)
            {
                advanceFlightsMethod.Invoke(debris, new object[] { 0.02f, false });
                Physics.Simulate(0.02f);
                if (player.Now == Player.State.Splatted) break;
            }
            var f9 = Match.Of(player.PlayerId);
            Check(player.Now == Player.State.Splatted && Mathf.Approximately(f9.health, 50f) && !Match.Dead(player.PlayerId),
                $"[9] ballistic flight chunk must squish for 50 hp (now={player.Now}, hp={f9.health}, dead={Match.Dead(player.PlayerId)})");
            if (flightPiece) UnityEngine.Object.DestroyImmediate(flightPiece.gameObject);
            Debug.Log("DebrisCrushCheck [9/9] ballistic DebrisManager flight crush OK");

            Debug.Log("DebrisCrushCheck PASS");
        }
        finally
        {
            if (playerGo) UnityEngine.Object.DestroyImmediate(playerGo);
            if (flyGo) UnityEngine.Object.DestroyImmediate(flyGo);
            if (matchHost) UnityEngine.Object.DestroyImmediate(matchHost);
            if (debrisHost) UnityEngine.Object.DestroyImmediate(debrisHost);
            Physics.simulationMode = prevSim;
        }
    }
}
