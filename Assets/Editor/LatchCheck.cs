using System;
using System.Linq;
using System.Reflection;
using AlliantTower;
using CedarRally;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Unity -batchmode -quit -projectPath <project> -executeMethod LatchCheck.Run
public static class LatchCheck
{
    const string ModelPath = "Assets/Player/BlueSuit.fbx";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);

        void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("LatchCheck failed: " + message);
        }

        SimulationMode prevSim = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        try
        {
            // Spawn BlueSuit with humanoid avatar and real ragdoll rig
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>().FirstOrDefault();
            Check(modelAsset != null && avatar != null && avatar.isValid && avatar.isHuman,
                "BlueSuit model or valid humanoid avatar missing");

            var go = UnityEngine.Object.Instantiate(modelAsset);
            go.name = "Latch test player";
            go.layer = Player.Layer;
            go.transform.position = new Vector3(0f, 1.5f, 0f);

            if (!go.TryGetComponent(out Animator animator)) animator = go.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;

            var cc = go.AddComponent<CharacterController>();
            cc.height = PlayerWalk.Height;
            cc.radius = PlayerWalk.Radius;
            cc.center = Vector3.up * (PlayerWalk.Height / 2f + cc.skinWidth);
            cc.minMoveDistance = 0f;

            var walk = go.AddComponent<PlayerWalk>();
            var ragdoll = go.AddComponent<PlayerRagdoll>();
            var cam = go.AddComponent<PlayerCamera>();
            var player = go.AddComponent<Player>();
            var weapons = go.AddComponent<Weapons>();
            player.keyboard = false;

            var flyGo = new GameObject("Test FlyCamera");
            var fly = flyGo.AddComponent<FlyCamera>();
            var camGo = new GameObject("Test Camera");
            camGo.transform.SetParent(flyGo.transform, false);
            camGo.AddComponent<Camera>();
            player.fly = fly;

            // Initialize components in EditMode batchmode without entering Play mode
            typeof(PlayerWalk).GetMethod("Awake", Private).Invoke(walk, null);
            typeof(PlayerRagdoll).GetMethod("Awake", Private).Invoke(ragdoll, null);
            typeof(PlayerCamera).GetMethod("Awake", Private).Invoke(cam, null);
            typeof(Player).GetMethod("Awake", Private).Invoke(player, null);
            typeof(Weapons).GetMethod("Awake", Private).Invoke(weapons, null);
            typeof(Player).GetProperty("Loadout", BindingFlags.Instance | BindingFlags.Public).SetValue(player, weapons);

            var fixedUpdate = (Action)typeof(PlayerRagdoll).GetMethod("FixedUpdate", Private).CreateDelegate(typeof(Action), ragdoll);
            var walkTick = (Action<float>)typeof(PlayerWalk).GetMethod("Walk", Private).CreateDelegate(typeof(Action<float>), walk);
            var chestField = typeof(PlayerRagdoll).GetField("chestBody", Private);
            var leftForearmField = typeof(PlayerRagdoll).GetField("leftForearm", Private);
            var rightForearmField = typeof(PlayerRagdoll).GetField("rightForearm", Private);
            var fellAtField = typeof(PlayerRagdoll).GetField("fellAt", Private);
            var downSinceField = typeof(PlayerRagdoll).GetField("downSince", Private);
            var stillSinceField = typeof(PlayerRagdoll).GetField("stillSince", Private);
            var cooldownField = typeof(PlayerRagdoll).GetField("latchCooldown", Private);
            var latchedAtField = typeof(PlayerRagdoll).GetField("latchedAt", Private);
            var commandProp = typeof(Player).GetProperty("Command", BindingFlags.Instance | BindingFlags.Public);

            var pelvisBody = ragdoll.Pelvis.GetComponent<Rigidbody>();
            var chestBody = (Rigidbody)chestField.GetValue(ragdoll);
            var leftForearm = (Rigidbody)leftForearmField.GetValue(ragdoll);
            var rightForearm = (Rigidbody)rightForearmField.GetValue(ragdoll);
            var onColliderReplaced = typeof(PlayerRagdoll).GetMethod("OnColliderReplaced", BindingFlags.Static | BindingFlags.NonPublic);
            Check(pelvisBody && chestBody && leftForearm && rightForearm && onColliderReplaced != null,
                "ragdoll pelvis/chest/forearms/OnColliderReplaced initialized");

            int BaseJointCount(Rigidbody rb) => rb.GetComponents<ConfigurableJoint>().Length;
            int baseChestJoints = BaseJointCount(chestBody);
            int baseLeftJoints = BaseJointCount(leftForearm);
            int baseRightJoints = BaseJointCount(rightForearm);

            void SetClimb(bool hold)
            {
                var cmd = new PlayerCommand { Climb = hold };
                commandProp.SetValue(player, cmd);
            }

            void BypassGraceAndCooldown()
            {
                fellAtField.SetValue(ragdoll, Time.time - 1f);
                cooldownField.SetValue(ragdoll, Time.time - 1f);
            }

            void Step(int count = 1, float dt = 0.02f)
            {
                for (int i = 0; i < count; i++)
                {
                    fixedUpdate();
                    Physics.Simulate(dt);
                }
            }

            // Static floor far enough below during flight tests, close for test 1
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "CityStreet";
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(200f, 1f, 200f);
            Physics.SyncTransforms();

            // 1. Reject flat ground
            player.Knock(Vector3.zero);
            Check(player.Now == Player.State.Down, "player entered Down state");
            BypassGraceAndCooldown();
            SetClimb(true);
            // Move ragdoll near flat floor (y=0 surface)
            pelvisBody.position = new Vector3(0f, 0.35f, 0f);
            chestBody.position = new Vector3(0f, 0.40f, 0f);
            Physics.SyncTransforms();
            Step(3);
            Check(!ragdoll.Latched, "must not latch onto flat ground");
            Debug.Log("LatchCheck [1/8] reject flat ground OK");

            // Move floor away for remaining air/debris tests
            floor.transform.position = new Vector3(0f, -100f, 0f);
            Physics.SyncTransforms();

            // 2. Latch onto intact static Piece
            var pieceGo = new GameObject("Wall piece");
            pieceGo.transform.position = new Vector3(0f, 2.0f, 0.65f);
            var pieceBox = pieceGo.AddComponent<BoxCollider>();
            pieceBox.size = new Vector3(2f, 2f, 0.4f);
            var piece = pieceGo.AddComponent<Piece>();
            typeof(Piece).GetMethod("Awake", Private).Invoke(piece, null);

            ragdoll.ResetStanding();
            go.transform.position = new Vector3(0f, 1.0f, 0f);
            player.StandUp(go.transform.position);
            player.Knock(Vector3.zero);
            BypassGraceAndCooldown();
            Physics.SyncTransforms();
            SetClimb(true);
            fixedUpdate();
            Check(ragdoll.Latched && piece.IsLatched && ragdoll.LatchedPiece == piece,
                "latched onto intact static Piece");
            Check(BaseJointCount(chestBody) == baseChestJoints + 1
                && BaseJointCount(leftForearm) == baseLeftJoints + 1
                && BaseJointCount(rightForearm) == baseRightJoints + 1,
                "exactly 3 latch joints created");

            // Verify auto-GetUp suppressed while held
            downSinceField.SetValue(ragdoll, Time.time - 20f);
            stillSinceField.SetValue(ragdoll, Time.time - 20f);
            for (int i = 0; i < 200; i++) fixedUpdate();
            Check(player.Now == Player.State.Down && ragdoll.Latched,
                "auto-GetUp suppressed while latched");
            Check((float)downSinceField.GetValue(ragdoll) >= Time.time - 0.05f,
                "downSince refreshed while latched");
            Debug.Log("LatchCheck [2/8] latch intact static Piece & suppress GetUp OK");

            // 3. Piece breaks & launches -> player goes flying with it
            Vector3 pieceStart = piece.transform.position;
            Vector3 pelvisStart = ragdoll.Pelvis.position;
            piece.Break(new Vector3(24f, 12f, 0f));
            Check(piece.Body != null && !piece.Body.isKinematic, "broken piece has dynamic body");
            Check(ragdoll.Latched && ragdoll.RidingDebris, "latch transferred to broken piece body immediately");
            Check(chestBody.GetComponents<ConfigurableJoint>().Any(j => j.connectedBody == piece.Body),
                "chest tether connected to piece.Body");

            Step(40);
            float pieceDeltaX = piece.Body.position.x - pieceStart.x;
            float pelvisDeltaX = ragdoll.Pelvis.position.x - pelvisStart.x;
            float distToPiece = Vector3.Distance(ragdoll.Pelvis.position, piece.Body.position);
            Debug.Log($"LatchCheck [3/8] pieceDeltaX={pieceDeltaX:F2} pelvisDeltaX={pelvisDeltaX:F2} dist={distToPiece:F2} pelvisVelX={pelvisBody.linearVelocity.x:F2}");
            Check(pieceDeltaX > 10f, $"piece moved > 10 m in +X (got {pieceDeltaX:F2})");
            Check(pelvisDeltaX > 9f, $"pelvis moved > 9 m in +X (got {pelvisDeltaX:F2})");
            Check(distToPiece < 2.2f, $"pelvis stayed near piece (got {distToPiece:F2} m)");
            Check(pelvisBody.linearVelocity.x > 5f && pelvisBody.linearVelocity.x < 45f,
                $"pelvis velocity realistic while riding (got {pelvisBody.linearVelocity.x:F2})");
            Debug.Log("LatchCheck [3/8] ride breaking piece OK");

            // 4. Release latch mid-flight
            SetClimb(false);
            fixedUpdate();
            Check(!ragdoll.Latched && !piece.IsLatched, "latch released cleanly when Space released");
            Check(BaseJointCount(chestBody) == baseChestJoints
                && BaseJointCount(leftForearm) == baseLeftJoints
                && BaseJointCount(rightForearm) == baseRightJoints,
                "all 3 latch joints removed on release");
            Check(pelvisBody.linearVelocity.x > 5f,
                $"player kept +X launch momentum after release (got {pelvisBody.linearVelocity.x:F2})");
            Debug.Log("LatchCheck [4/8] release mid-flight & preserve momentum OK");

            // 5. Latch mid-air onto an already-broken flying Piece
            pieceGo.SetActive(false);
            var flyingGo = new GameObject("Flying debris piece");
            flyingGo.transform.position = chestBody.position + new Vector3(0.4f, 0f, 0.45f);
            var flyingBox = flyingGo.AddComponent<BoxCollider>();
            flyingBox.size = new Vector3(1.5f, 1.5f, 0.4f);
            var flyingPiece = flyingGo.AddComponent<Piece>();
            typeof(Piece).GetMethod("Awake", Private).Invoke(flyingPiece, null);
            flyingPiece.Break(new Vector3(-18f, 8f, 0f));

            BypassGraceAndCooldown();
            Physics.SyncTransforms();
            SetClimb(true);
            fixedUpdate();
            Check(ragdoll.Latched && ragdoll.LatchedPiece == flyingPiece,
                "latched mid-air onto already-broken flying Piece");
            float flyStartX = flyingPiece.Body.position.x;
            float flyPelvisStartX = ragdoll.Pelvis.position.x;
            Step(25);
            float flyPieceDeltaX = flyingPiece.Body.position.x - flyStartX;
            float flyPelvisDeltaX = ragdoll.Pelvis.position.x - flyPelvisStartX;
            Debug.Log($"LatchCheck [5/8] flyPieceDeltaX={flyPieceDeltaX:F2} flyPelvisDeltaX={flyPelvisDeltaX:F2}");
            Check(flyPieceDeltaX < -4f && flyPelvisDeltaX < -3.5f,
                "traveled with already-broken flying Piece");
            Debug.Log("LatchCheck [5/8] latch already-broken flying piece OK");

            // 6. Collider-replacement transfer (OnColliderReplaced)
            SetClimb(false);
            fixedUpdate();
            flyingGo.SetActive(false);
            var oldGo = new GameObject("Old intact wall");
            oldGo.transform.position = chestBody.position + new Vector3(0f, 0f, 0.6f);
            var oldBox = oldGo.AddComponent<BoxCollider>();
            oldBox.size = new Vector3(2f, 2f, 0.4f);
            var oldPiece = oldGo.AddComponent<Piece>();
            typeof(Piece).GetMethod("Awake", Private).Invoke(oldPiece, null);

            BypassGraceAndCooldown();
            Physics.SyncTransforms();
            SetClimb(true);
            fixedUpdate();
            Check(ragdoll.Latched && ragdoll.LatchedPiece == oldPiece, "latched onto old wall piece");

            var fragGo = new GameObject("Replacement fragment");
            fragGo.transform.position = oldGo.transform.position;
            var fragBox = fragGo.AddComponent<BoxCollider>();
            fragBox.size = new Vector3(1.2f, 1.2f, 0.35f);
            var fragment = fragGo.AddComponent<Piece>();
            typeof(Piece).GetMethod("Awake", Private).Invoke(fragment, null);
            oldBox.enabled = false;
            Physics.SyncTransforms();

            onColliderReplaced.Invoke(null, new object[] { oldBox });
            Check(ragdoll.Latched && ragdoll.LatchedPiece == fragment && !oldPiece.IsLatched && fragment.IsLatched,
                "OnColliderReplaced transferred latch from old wall to fragment");
            Debug.Log("LatchCheck [6/8] OnColliderReplaced transfer OK");

            // 7. ResetStanding() cleanup
            ragdoll.ResetStanding();
            Check(!ragdoll.Latched && !fragment.IsLatched, "ResetStanding cleared latch and piece count");
            Check(BaseJointCount(chestBody) == baseChestJoints
                && BaseJointCount(leftForearm) == baseLeftJoints
                && BaseJointCount(rightForearm) == baseRightJoints,
                "ResetStanding removed all latch joints");
            Debug.Log("LatchCheck [7/8] ResetStanding cleanup OK");

            // 8. Climb after latching onto a tall stationary building wall
            oldGo.SetActive(false);
            fragGo.SetActive(false);
            var climbWallGo = new GameObject("Tall climbable building wall");
            climbWallGo.transform.position = new Vector3(0f, 5f, 0.95f); // front face at z = 0.45
            var climbWallBox = climbWallGo.AddComponent<BoxCollider>();
            climbWallBox.size = new Vector3(4f, 10f, 1f);
            var climbPiece = climbWallGo.AddComponent<Piece>();
            typeof(Piece).GetMethod("Awake", Private).Invoke(climbPiece, null);

            weapons.Select(Weapon.Rockets);
            Check(!weapons.IsHolstered, "weapon starts unholstered before latch-to-climb");

            go.transform.position = new Vector3(0f, 2f, 0f);
            player.StandUp(go.transform.position);
            player.Knock(Vector3.zero);
            BypassGraceAndCooldown();
            Physics.SyncTransforms();
            commandProp.SetValue(player, new PlayerCommand { Climb = true, Move = Vector2.zero });
            fixedUpdate();
            Check(ragdoll.Latched && ragdoll.LatchedPiece == climbPiece && player.CanClimbFromLatch,
                "latched onto tall stationary wall and CanClimbFromLatch");

            latchedAtField.SetValue(ragdoll, Time.time - 1f);
            var climbCmd = new PlayerCommand { Climb = true, Move = Vector2.up };
            commandProp.SetValue(player, climbCmd);
            fixedUpdate();
            Check(!ragdoll.Latched && !climbPiece.IsLatched, "released latch upon starting climb");
            Check(player.Now == Player.State.OnFoot && player.Climbing, "transitioned directly into wall climbing");
            Check(!weapons.IsHolstered, "weapon remains unholstered when climbing from latch");

            // Turn camera AWAY from the wall (yaw 180) and keep climbing
            cam.Yaw = 180f;
            float climbStartY = go.transform.position.y;
            for (int i = 0; i < 30; i++)
            {
                commandProp.SetValue(player, climbCmd);
                walk.move = climbCmd.Move;
                walkTick(0.02f);
            }
            float climbDeltaY = go.transform.position.y - climbStartY;
            Debug.Log($"LatchCheck [8/8] climbDeltaY={climbDeltaY:F2} climbing={player.Climbing} holstered={weapons.IsHolstered}");
            Check(climbDeltaY > 1.0f && player.Climbing, $"climbed > 1.0 m while facing away (got {climbDeltaY:F2})");

            // Releasing Space stops climbing
            var releaseCmd = new PlayerCommand { Climb = false, Move = Vector2.up };
            commandProp.SetValue(player, releaseCmd);
            walk.move = releaseCmd.Move;
            walkTick(0.02f);
            Check(!player.Climbing, "releasing Space stops climbing");

            // Climbing directly on foot also works while unholstered
            cam.Yaw = 0f;
            float footStartY = go.transform.position.y;
            for (int i = 0; i < 20; i++)
            {
                commandProp.SetValue(player, climbCmd);
                walk.move = climbCmd.Move;
                walkTick(0.02f);
            }
            float footClimbDeltaY = go.transform.position.y - footStartY;
            Check(player.Climbing && !weapons.IsHolstered && footClimbDeltaY > 0.5f,
                $"direct wall climb works unholstered (deltaY={footClimbDeltaY:F2}, climbing={player.Climbing}, holstered={weapons.IsHolstered})");
            Debug.Log($"LatchCheck [8/8] unholstered direct climbDeltaY={footClimbDeltaY:F2} OK");
            Debug.Log("LatchCheck [8/8] climb after latching OK");

            Debug.Log("LatchCheck PASS");
        }
        finally
        {
            Physics.simulationMode = prevSim;
        }
    }
}
