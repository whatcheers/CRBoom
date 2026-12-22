using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AlliantTower;
using CedarRally;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Unity -batchmode -quit -projectPath <project> -executeMethod FallSplatCheck.Run
public static class FallSplatCheck
{
    const string ModelPath = "Assets/Player/BlueSuit.fbx";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;

    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);

        void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("FallSplatCheck failed: " + message);
        }

        SimulationMode prevSim = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        var riverInstance = typeof(RiverPhysics).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);
        var prevRiver = RiverPhysics.Instance;
        GameObject tempWaterHost = null;

        try
        {
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>().FirstOrDefault();
            Check(modelAsset != null && avatar != null && avatar.isValid && avatar.isHuman,
                "BlueSuit model or valid humanoid avatar missing");

            var go = UnityEngine.Object.Instantiate(modelAsset);
            go.name = "Splat test player";
            go.layer = Player.Layer;
            go.transform.position = new Vector3(0f, 1.0f, 0f);

            if (!go.TryGetComponent(out Animator animator)) animator = go.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;
            foreach (var skin in go.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.updateWhenOffscreen = true;

            var cc = go.AddComponent<CharacterController>();
            cc.height = PlayerWalk.Height;
            cc.radius = PlayerWalk.Radius;
            cc.center = Vector3.up * (PlayerWalk.Height / 2f + cc.skinWidth);
            cc.stepOffset = 0.45f;
            cc.slopeLimit = 50f;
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

            var carGo = new GameObject("Test Car");
            carGo.transform.position = new Vector3(1.2f, 0.5f, 0f);
            carGo.AddComponent<BoxCollider>().size = new Vector3(1.8f, 1.4f, 4.2f);
            var carRb = carGo.AddComponent<Rigidbody>();
            carRb.isKinematic = true;
            var testCar = carGo.AddComponent<RallyCar>();

            typeof(PlayerWalk).GetMethod("Awake", Private).Invoke(walk, null);
            typeof(PlayerRagdoll).GetMethod("Awake", Private).Invoke(ragdoll, null);
            typeof(PlayerCamera).GetMethod("Awake", Private).Invoke(cam, null);
            typeof(Player).GetMethod("Awake", Private).Invoke(player, null);
            typeof(Weapons).GetMethod("Awake", Private).Invoke(weapons, null);
            typeof(Player).GetProperty("Loadout", BindingFlags.Instance | BindingFlags.Public).SetValue(player, weapons);
            typeof(Player).GetField("cars", Private).SetValue(player, new[] { testCar });

            var walkTick = (Action<float>)typeof(PlayerWalk).GetMethod("Walk", Private).CreateDelegate(typeof(Action<float>), walk);
            var ragdollTick = (Action)typeof(PlayerRagdoll).GetMethod("FixedUpdate", Private).CreateDelegate(typeof(Action), ragdoll);
            var poseSplatted = (Action<float>)typeof(PlayerWalk).GetMethod("PoseSplatted", Private).CreateDelegate(typeof(Action<float>), walk);
            var tickSplat = (Action<float>)typeof(Player).GetMethod("TickSplat", Private | BindingFlags.NonPublic).CreateDelegate(typeof(Action<float>), player);
            var recoverFromSplat = typeof(Player).GetMethod("RecoverFromSplat", Private);
            var resetSplatPose = typeof(PlayerWalk).GetMethod("ResetSplatPose", Private);
            var fellAtField = typeof(PlayerRagdoll).GetField("fellAt", Private);
            var cooldownField = typeof(PlayerRagdoll).GetField("latchCooldown", Private);
            var commandProp = typeof(Player).GetProperty("Command", BindingFlags.Instance | BindingFlags.Public);
            var armature = (Transform)typeof(PlayerWalk).GetField("armature", Private).GetValue(walk);
            var armatureRestScale = (Vector3)typeof(PlayerWalk).GetField("armatureRestScale", Private).GetValue(walk);
            var armatureRestRot = (Quaternion)typeof(PlayerWalk).GetField("armatureRestRot", Private).GetValue(walk);
            var armatureUpAxis = (Vector3)typeof(PlayerWalk).GetField("armatureUpAxis", Private).GetValue(walk);
            var splatPopField = typeof(PlayerWalk).GetField("splatPop", Private);

            Check(armature != null, "Armature cached in PlayerWalk.BindPose");

            float AxisComponent(Vector3 v, Vector3 axis) =>
                v.x * axis.x + v.y * axis.y + v.z * axis.z;

            // Main flat floor at y = 0
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "CityStreet";
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(200f, 1f, 200f);
            var floorMat = new Material(Shader.Find("Standard")) { color = Color.white };
            var checker = new Texture2D(64, 64, TextureFormat.RGB24, false);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    checker.SetPixel(x, y, ((x / 32) + (y / 32)) % 2 == 0 ? new Color(0.32f, 0.34f, 0.37f) : new Color(0.40f, 0.42f, 0.46f));
            checker.Apply();
            checker.wrapMode = TextureWrapMode.Repeat;
            checker.filterMode = FilterMode.Point;
            floorMat.mainTexture = checker;
            floorMat.mainTextureScale = new Vector2(120f, 120f);
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;
            Physics.SyncTransforms();

            bool UprightDrop(float startY, float dt, out bool screamedMidAir, out float impactVy, int maxTicks = 400)
            {
                screamedMidAir = false;
                impactVy = 0f;
                go.transform.rotation = Quaternion.identity;
                walk.Place(new Vector3(0f, startY, 0f), Vector3.zero);
                Physics.SyncTransforms();
                for (int i = 0; i < maxTicks; i++)
                {
                    if (player.Now == Player.State.Splatted) return true;
                    float prevVy = walk.Velocity.y;
                    walkTick(dt);
                    if (player.Now == Player.State.OnFoot && !walk.Grounded && player.FallScreaming)
                        screamedMidAir = true;
                    if (walk.Grounded || player.Now == Player.State.Splatted)
                    {
                        impactVy = prevVy;
                        return player.Now == Player.State.Splatted;
                    }
                }
                return player.Now == Player.State.Splatted;
            }

            // 1. Short falls (10 m and 15.5 m) must NOT scream or splat
            bool splat10 = UprightDrop(10f, 0.02f, out bool scream10, out float vy10);
            Check(!splat10 && !scream10 && player.Now == Player.State.OnFoot && !player.FallScreaming,
                $"10m drop should land normally (splat={splat10}, scream={scream10}, vy={vy10:F2})");
            bool splat15 = UprightDrop(15.5f, 0.02f, out bool scream15, out float vy15);
            Check(!splat15 && !scream15 && player.Now == Player.State.OnFoot && !player.FallScreaming,
                $"15.5m drop should land normally (splat={splat15}, scream={scream15}, vy={vy15:F2})");
            Debug.Log($"FallSplatCheck [1/6] short drops OK (10m vy={vy10:F1}, 15.5m vy={vy15:F1})");

            // 2. High upright fall (25 m): silent mid-air -> SPLAT + Dean Scream on impact -> flat squash -> 5s lock -> recovery
            bool splat25 = UprightDrop(25f, 0.02f, out bool scream25MidAir, out float vy25);
            Check(!scream25MidAir, "25m upright fall must NOT scream before impact");
            Check(splat25 && player.Now == Player.State.Splatted && player.Splatted,
                $"25m upright fall must enter Splatted state (vy={vy25:F2})");
            Check(player.FallScreaming, "25m upright fall must play Dean Scream on ground impact");
            Check(player.SplatRemaining > 4.9f, $"initial splat remaining should be ~5s (got {player.SplatRemaining:F2})");

            // Advance pose slightly past impact wobble so we inspect settled pancake scale & silhouette
            poseSplatted(0.25f);
            float flatFactor = AxisComponent(armature.localScale, armatureUpAxis) / AxisComponent(armatureRestScale, armatureUpAxis);
            Vector3 horizMask = Vector3.one - armatureUpAxis;
            float wideFactor = AxisComponent(armature.localScale, horizMask) / AxisComponent(armatureRestScale, horizMask);
            Check(flatFactor < 0.1f, $"Armature must be squashed flat vertically (got {flatFactor:F3})");
            Check(wideFactor > 1.3f, $"Armature must be widened horizontally (got {wideFactor:F3})");

            // Verify strict 5-second lock: move, jump, fly, car, teleport all blocked
            Vector3 lockedPos = go.transform.position;
            walk.move = Vector2.up;
            walk.jump = true;
            player.ToggleFly();
            Check(!player.Flying, "ToggleFly must be blocked while Splatted");
            player.UseCar();
            Check(player.Now == Player.State.Splatted && player.Car == null, "UseCar must be blocked while Splatted");
            bool teleported = player.TryTeleportTo(new Vector3(20f, 0f, 20f));
            Check(!teleported, "TryTeleportTo must be blocked while Splatted");
            Check(Vector3.Distance(go.transform.position, lockedPos) < 0.001f, "position must remain frozen while Splatted");
            player.Knock(new Vector3(10f, 5f, 0f));
            Check(player.Now == Player.State.Splatted, "Knock must be blocked while Splatted");

            // Render visual proof screenshot of the flattened BlueSuit pancake
            RenderSplatScreenshot(go.transform, floor.transform.position.y + 0.5f, "splat-check.png");

            // Advance through 4.5s: still splatted
            for (int i = 0; i < 90; i++) tickSplat(0.05f);
            Check(player.Now == Player.State.Splatted && player.SplatRemaining > 0.4f && player.SplatRemaining < 0.6f,
                $"must stay splatted until 5.0s (remaining={player.SplatRemaining:F2})");
            // Advance past 5.0s: recovers cleanly
            for (int i = 0; i < 15; i++) tickSplat(0.05f);
            Check(player.Now == Player.State.OnFoot && !player.Splatted,
                $"must recover to OnFoot after 5.0s (now={player.Now})");
            Check((float)splatPopField.GetValue(walk) > 0f, "elastic pop-back must start on recovery");
            resetSplatPose.Invoke(walk, null);
            Check(Vector3.Distance(armature.localScale, armatureRestScale) < 0.0001f,
                $"Armature scale must restore to exact rest scale (got {armature.localScale})");
            Check(Quaternion.Angle(armature.localRotation, armatureRestRot) < 0.05f,
                "Armature rotation must restore to exact rest rotation");
            Debug.Log($"FallSplatCheck [2/6] 25m upright fall OK (flat={flatFactor:F3}, wide={wideFactor:F2}, vy={vy25:F1})");

            // 3. High ragdoll fall (25 m) -> silent mid-air -> Down -> Splatted + Dean Scream on impact -> recover
            ragdoll.ResetStanding();
            walk.Place(new Vector3(0f, 25f, 0f), Vector3.zero);
            Physics.SyncTransforms();
            player.Knock(Vector3.zero);
            Check(player.Now == Player.State.Down, "ragdoll started in Down state");
            bool ragdollScreamMidAir = false;
            bool ragdollSplatted = false;
            for (int i = 0; i < 250; i++)
            {
                ragdollTick();
                Physics.Simulate(0.02f);
                if (player.Now == Player.State.Down && player.FallScreaming) ragdollScreamMidAir = true;
                if (player.Now == Player.State.Splatted) { ragdollSplatted = true; break; }
            }
            Check(!ragdollScreamMidAir, "25m ragdoll fall must NOT scream before impact");
            Check(ragdollSplatted && player.Now == Player.State.Splatted,
                "25m ragdoll fall must transition Down -> Splatted on impact");
            Check(player.FallScreaming, "25m ragdoll fall must play Dean Scream on ground impact");
            for (int i = 0; i < 105; i++) tickSplat(0.05f);
            Check(player.Now == Player.State.OnFoot, "ragdoll splat must recover after 5.0s");
            resetSplatPose.Invoke(walk, null);
            Debug.Log("FallSplatCheck [3/6] 25m ragdoll fall OK");

            // 4. Mid-air latch save resets drop height (no scream or splat on final short drop)
            var wallGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wallGo.name = "SaveWall";
            wallGo.transform.position = new Vector3(0f, 8f, 100f);
            wallGo.transform.localScale = new Vector3(8f, 14f, 0.6f);
            var savePiece = wallGo.AddComponent<Piece>();
            typeof(Piece).GetMethod("Awake", Private).Invoke(savePiece, null);

            walk.Place(new Vector3(0f, 25f, 0f), Vector3.zero);
            Physics.SyncTransforms();
            player.Knock(Vector3.zero);
            fellAtField.SetValue(ragdoll, Time.time - 1f);
            cooldownField.SetValue(ragdoll, Time.time - 1f);
            bool wallPlaced = false;
            bool latchedSave = false;
            for (int i = 0; i < 200; i++)
            {
                float py = ragdoll.Pelvis.position.y;
                if (!wallPlaced && py <= 8f)
                {
                    // Position the wall right beside the plummeting player ~5-8 m up so releasing drops safely (< 18 m)
                    wallGo.transform.position = new Vector3(ragdoll.Pelvis.position.x, Mathf.Max(5f, py - 1f), ragdoll.Pelvis.position.z + 0.75f);
                    Physics.SyncTransforms();
                    wallPlaced = true;
                    commandProp.SetValue(player, new PlayerCommand { Climb = true });
                }
                else if (latchedSave)
                    break;
                ragdollTick();
                Physics.Simulate(0.02f);
                if (ragdoll.Latched) latchedSave = true;
            }
            Check(latchedSave, $"expected player to latch onto SaveWall mid-fall (pelvis={ragdoll.Pelvis.position}, wall={wallGo.transform.position}, now={player.Now})");
            Check(!player.FallScreaming, "mid-air latch save must stay silent");

            // Release latch and drop final ~5-8 m to floor -> must NOT splat or scream!
            commandProp.SetValue(player, new PlayerCommand { Climb = false });
            bool splattedAfterSave = false;
            for (int i = 0; i < 120; i++)
            {
                ragdollTick();
                Physics.Simulate(0.02f);
                if (player.Now == Player.State.Splatted) { splattedAfterSave = true; break; }
            }
            Check(!splattedAfterSave && !player.FallScreaming, "releasing latch ~5-8m above ground must NOT splat or scream");
            wallGo.SetActive(false);
            if (player.Now == Player.State.Down)
            {
                ragdoll.ResetStanding();
                player.StandUp(go.transform.position);
            }
            Debug.Log("FallSplatCheck [4/6] mid-air latch save OK");

            // 5. Sloped ramp (25 deg) splat aligns Armature flush to ramp normal
            floor.SetActive(false);
            var ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ramp.name = "TestRamp";
            ramp.transform.position = new Vector3(0f, -0.5f, 0f);
            ramp.transform.rotation = Quaternion.Euler(25f, 0f, 0f);
            ramp.transform.localScale = new Vector3(60f, 1f, 60f);
            Physics.SyncTransforms();

            bool splatRamp = UprightDrop(25f, 0.02f, out bool screamRampMidAir, out float vyRamp);
            Check(splatRamp && !screamRampMidAir && player.Now == Player.State.Splatted && player.FallScreaming,
                $"25m fall onto 25deg ramp must splat and scream on impact (splat={splatRamp}, screamMidAir={screamRampMidAir}, screaming={player.FallScreaming}, now={player.Now}, vy={vyRamp:F2})");
            float normalAngle = Vector3.Angle(player.SplatNormal, ramp.transform.up);
            Check(normalAngle < 1.5f, $"SplatNormal must match ramp normal (angle diff={normalAngle:F2})");
            poseSplatted(0.25f);
            float armRotDiff = Quaternion.Angle(armature.localRotation, armatureRestRot);
            Check(armRotDiff > 20f && armRotDiff < 30f, $"Armature must tilt flush with 25deg ramp (diff={armRotDiff:F2})");
            recoverFromSplat.Invoke(player, new object[] { null });
            resetSplatPose.Invoke(walk, null);
            Check(Quaternion.Angle(armature.localRotation, armatureRestRot) < 0.05f,
                "Armature rotation must restore after ramp splat");
            ramp.SetActive(false);
            floor.SetActive(true);
            Physics.SyncTransforms();
            Debug.Log($"FallSplatCheck [5/6] sloped ramp splat OK (normalDiff={normalAngle:F2}, tilt={armRotDiff:F1}deg)");

            // 6. Landing in shallow river water (0.8 m over the floor) does NOT splat or scream
            tempWaterHost = new GameObject("TempRiver");
            var river = tempWaterHost.AddComponent<RiverPhysics>();
            int cells = (int)typeof(RiverPhysics).GetField("GridW", StaticPrivate).GetRawConstantValue()
                * (int)typeof(RiverPhysics).GetField("GridH", StaticPrivate).GetRawConstantValue();
            typeof(RiverPhysics).GetField("waterGrid", Private).SetValue(river, Enumerable.Repeat(0.8f, cells).ToArray());
            typeof(RiverPhysics).GetField("gridReady", Private).SetValue(river, true);
            riverInstance.SetValue(null, river);
            Check(river.SampleWaterY(Vector3.zero, out float testWaterY) && Mathf.Approximately(testWaterY, 0.8f), "test river must cover the drop point");

            bool splatWater = UprightDrop(25f, 0.02f, out bool screamWater, out _);
            Check(!splatWater && !screamWater && player.Now == Player.State.OnFoot,
                $"25m drop into the river must NOT scream or splat (splat={splatWater}, scream={screamWater})");
            Debug.Log("FallSplatCheck [6/6] water landing save OK");

            Debug.Log("FallSplatCheck PASS");
        }
        finally
        {
            riverInstance.SetValue(null, prevRiver);
            if (tempWaterHost) UnityEngine.Object.DestroyImmediate(tempWaterHost);
            Physics.simulationMode = prevSim;
        }
    }

    static void RenderSplatScreenshot(Transform player, float floorY, string filename)
    {
        var lightGo = new GameObject("TempSun");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.25f;
        lightGo.transform.rotation = Quaternion.Euler(48f, -32f, 0f);

        var camGo = new GameObject("SplatPreviewCam");
        var camera = camGo.AddComponent<Camera>();
        camera.fieldOfView = 45f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 40f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.58f, 0.72f, 0.88f);

        // Two-panel side-by-side: 3/4 view on left, top-down view on right
        const int halfW = 640, h = 640;
        var combined = new Texture2D(halfW * 2, h, TextureFormat.RGB24, false);
        var prev = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(halfW, h, 24);
        var temp = new Texture2D(halfW, h, TextureFormat.RGB24, false);
        camera.targetTexture = rt;
        RenderTexture.active = rt;

        Vector3 target = new Vector3(player.position.x, floorY + 0.05f, player.position.z);

        // Panel 1: crisp 3/4 hero angle showing flatness + full starfish silhouette
        camera.transform.position = target + new Vector3(2.35f, 1.75f, 2.55f);
        camera.transform.LookAt(target);
        camera.Render();
        temp.ReadPixels(new Rect(0, 0, halfW, h), 0, 0);
        temp.Apply();
        combined.SetPixels(0, 0, halfW, h, temp.GetPixels());

        // Panel 2: top-down comic pancake silhouette
        camera.transform.position = target + new Vector3(0f, 3.8f, 0.05f);
        camera.transform.LookAt(target);
        camera.Render();
        temp.ReadPixels(new Rect(0, 0, halfW, h), 0, 0);
        temp.Apply();
        combined.SetPixels(halfW, 0, halfW, h, temp.GetPixels());

        combined.Apply();
        string outPath = Path.Combine(Application.dataPath, "..", filename);
        File.WriteAllBytes(outPath, combined.EncodeToPNG());
        Debug.Log("FallSplatCheck screenshot written: " + outPath);

        RenderTexture.active = prev;
        camera.targetTexture = null;
        RenderTexture.ReleaseTemporary(rt);
        UnityEngine.Object.DestroyImmediate(temp);
        UnityEngine.Object.DestroyImmediate(combined);
        UnityEngine.Object.DestroyImmediate(camGo);
        UnityEngine.Object.DestroyImmediate(lightGo);
    }
}
