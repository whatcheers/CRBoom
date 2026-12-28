using System;
using System.IO;
using CedarRally;
using AlliantTower.EditorTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// -batchmode -executeMethod AudiDowntownSmoke.Run (no -quit)
[InitializeOnLoad]
public static class AudiDowntownSmoke
{
    const string Pending = "CRBoom.AudiDowntownSmoke";
    const string ScenePath = ReducedSceneBuilder.ScenePath;
    static double deadline;
    static float firstSeen = -1f;
    static bool seated;

    static AudiDowntownSmoke()
    {
        if (SessionState.GetBool(Pending, false)) Watch();
    }

    public static void BuildPreview()
    {
        if (!Application.isBatchMode || !File.Exists(ScenePath)) throw new InvalidOperationException("Missing reduced scene or batch mode");
        bool ok = RealWindows.Build("Build/AudiPreview/CRBoom.exe", sourceScene: ScenePath);
        EditorApplication.Exit(ok ? 0 : 1);
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        SessionState.SetBool(Pending, true);
        Watch();
        EditorApplication.EnterPlaymode();
    }

    static void Watch()
    {
        deadline = EditorApplication.timeSinceStartup + 150;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup >= deadline)
                throw new TimeoutException($"Audi downtown timeout, player={Player.Instance}, cars={Player.Instance?.AllCars?.Length}, fixed={Time.fixedTime}, seen={firstSeen}, seated={seated}");
            if (!EditorApplication.isPlaying || !Application.isPlaying) return;
            var player = Player.Instance;
            if (!player || player.AllCars == null) return;
            if (player.gameObject.scene.path != ScenePath || Campaign.Active || SessionManager.Online)
                throw new Exception("Expected local free play in " + ScenePath);
            RallyCar car = null;
            foreach (var candidate in player.AllCars)
            {
                if (!candidate || !candidate.GetComponent<AudiE2>()) continue;
                if (car) throw new Exception("Duplicate Audi in player roster");
                car = candidate;
            }
            if (!car) return;
            if (firstSeen < 0f)
            {
                firstSeen = Time.fixedTime;
                Debug.Log($"AudiDowntownSmoke player={player.transform.position}");
                foreach (var candidate in player.AllCars)
                    if (candidate) Debug.Log($"AudiDowntownSmoke {candidate.name} transform={candidate.transform.position} physics={candidate.GetComponent<Rigidbody>().position}");
            }
            if (!seated)
            {
                if (Time.fixedTime - firstSeen < 2f) return;
                float distance = Vector3.Distance(player.transform.position, car.transform.position);
                Debug.Log($"AudiDowntownSmoke cars={player.AllCars.Length} distance={distance:F2} m position={car.transform.position} grounded={car.GroundedWheelCount} speed={car.speedKmh:F2}");
                Capture(car);
                if (car.occupied || car.GroundedWheelCount != 4 || distance > 40f || car.speedKmh > 4f)
                    throw new Exception("Invalid free play parking");
                player.SetSeat(car);
                seated = true;
                firstSeen = Time.fixedTime;
                return;
            }
            if (Time.fixedTime - firstSeen < 0.35f) return;
            if (player.Car != car || !car.occupied || !car.playerControl)
                throw new Exception("Failed to take control");
            CheckSeatedClearance(player, car);
            Debug.Log("AudiDowntownSmoke PASS");
            Finish(0);
        }
        catch (Exception ex) { Debug.LogException(ex); Finish(1); }
    }

    static void CheckSeatedClearance(Player player, RallyCar car)
    {
        var model = car.transform.Find("Model");
        float floorY = model ? model.localPosition.y : -RallyCarSpawner.RideHeight;
        var roofProp = typeof(RallyCar).GetProperty("RoofOverSeat", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        float roofOverSeat = (float)roofProp.GetValue(car);
        float roofLocalY = roofOverSeat - floorY;
        float minLocalY = float.PositiveInfinity, maxLocalY = float.NegativeInfinity;
        int vertCount = 0;
        var baked = new Mesh();
        try
        {
            foreach (var skin in player.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!skin || !skin.enabled || !skin.gameObject.activeInHierarchy) continue;
                baked.Clear();
                skin.BakeMesh(baked, false);
                var verts = baked.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    float y = car.transform.InverseTransformPoint(skin.transform.TransformPoint(verts[i])).y - floorY;
                    if (y < minLocalY) minLocalY = y;
                    if (y > maxLocalY) maxLocalY = y;
                    vertCount++;
                }
            }
        }
        finally
        {
            UnityEngine.Object.Destroy(baked);
        }
        CaptureSeated(car);
        Debug.Log($"AudiDowntownSmoke seated verts={vertCount} roofLocalY={roofLocalY:F3} maxLocalY={maxLocalY:F3} minLocalY={minLocalY:F3}");
        if (!float.IsFinite(roofOverSeat))
            throw new Exception($"Expected finite RoofOverSeat, got {roofOverSeat}");
        if (vertCount == 0)
            throw new Exception("No active SkinnedMeshRenderer vertices baked for seated player");
        if (maxLocalY >= 1.29f)
            throw new Exception($"Seated head clears roof failed: maxLocalY={maxLocalY:F3} >= 1.290");
        if (minLocalY <= 0.17f)
            throw new Exception($"Seated feet clearance failed: minLocalY={minLocalY:F3} <= 0.170");
    }

    static void CaptureSeated(RallyCar car)
    {
        const int w = 800, h = 500;
        var sheet = new Texture2D(2 * w, h, TextureFormat.RGB24, false);
        var camera = new GameObject("Audi seated camera").AddComponent<Camera>();
        camera.enabled = false;
        camera.fieldOfView = 35f;
        camera.nearClipPlane = .05f;
        var prev = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(w, h, 24);
        try
        {
            camera.targetTexture = rt;
            var t = car.transform;
            Vector3 target = t.TransformPoint(new Vector3(0f, 0.62f, -0.15f));
            Vector3[] offsets =
            {
                new Vector3(-2.5f, 1.05f, 2.2f),
                new Vector3(-3.8f, 0.75f, -0.15f)
            };
            for (int i = 0; i < offsets.Length; i++)
            {
                camera.transform.position = t.TransformPoint(offsets[i]);
                camera.transform.LookAt(target);
                camera.Render();
                RenderTexture.active = rt;
                sheet.ReadPixels(new Rect(0, 0, w, h), i * w, 0);
            }
            Directory.CreateDirectory("Logs");
            File.WriteAllBytes("Logs/AudiSeatedSmoke.jpg", sheet.EncodeToJPG(94));
        }
        finally
        {
            RenderTexture.active = prev;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(camera.gameObject);
            UnityEngine.Object.Destroy(sheet);
        }
    }

    static void Capture(RallyCar car)
    {
        const int w = 800, h = 500;
        var sheet = new Texture2D(2*w,h,TextureFormat.RGB24,false);
        var camera = new GameObject("Audi street camera").AddComponent<Camera>();
        camera.enabled = false;
        camera.fieldOfView = 35f;
        camera.nearClipPlane = .07f;
        var prev = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(w,h,24);
        try
        {
            camera.targetTexture = rt;
            var t = car.transform;
            Vector3 target = t.TransformPoint(Vector3.up * .4f);
            for (int i=0; i<2; ++i)
            {
                float best = float.PositiveInfinity;
                foreach (float x in new[] { -3.7f, 3.7f, -1.8f, 1.8f })
                foreach (float y in new[] { 1.65f, 3.2f, 5f })
                {
                    var eye = t.TransformPoint(new Vector3(x, y, i == 0 ? 5f : -5f));
                    float cost = y - .3f*Mathf.Abs(x);
                    foreach (var hit in Physics.RaycastAll(eye, target-eye, Vector3.Distance(eye,target), ~0, QueryTriggerInteraction.Ignore))
                        if (!hit.collider.transform.IsChildOf(t)) cost += 10f;
                    if (cost >= best) continue;
                    best = cost;
                    camera.transform.position = eye;
                }
                camera.transform.LookAt(target);
                camera.Render();
                RenderTexture.active = rt;
                sheet.ReadPixels(new Rect(0,0,w,h), i*w, 0);
            }
            Directory.CreateDirectory("Logs");
            File.WriteAllBytes("Logs/AudiDowntownSmoke.jpg", sheet.EncodeToJPG(94));
        }
        finally
        {
            RenderTexture.active = prev;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(camera.gameObject);
            UnityEngine.Object.Destroy(sheet);
        }
    }

    static void Finish(int code)
    {
        SessionState.EraseBool(Pending);
        EditorApplication.update -= Tick;
        EditorApplication.Exit(code);
    }
}
