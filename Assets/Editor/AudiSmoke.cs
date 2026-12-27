using System;
using System.IO;
using CedarRally;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// -batchmode -executeMethod AudiSmoke.Run (no -quit, the test exits after Play Mode)
[InitializeOnLoad]
public static class AudiSmoke
{
    const string Pending = "CRBoom.AudiSmoke";
    static RallyCar car;
    static AudiE2 audi;
    static Camera camera;
    static Texture2D sheet;
    static int phase;
    static float start, boost, speed;
    static double deadline;
    static bool recovered, errors;

    static AudiSmoke()
    {
        if (SessionState.GetBool(Pending, false)) Watch();
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(Pending, true);
        Watch();
        EditorApplication.EnterPlaymode();
    }

    static void Watch()
    {
        deadline = EditorApplication.timeSinceStartup + 120;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        Application.logMessageReceived -= CheckLog;
        Application.logMessageReceived += CheckLog;
    }

    static void CheckLog(string message, string stack, LogType type)
    {
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) errors = true;
    }

    static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static void Tick()
    {
        try
        {
            Require(EditorApplication.timeSinceStartup < deadline, "Play mode timeout");
            if (!EditorApplication.isPlaying || !Application.isPlaying) return;
            Require(!errors, "Unity logged an error. See earlier log.");
            float elapsed = Time.fixedTime - start;
            switch (phase)
            {
                case 0:
                    var road = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    road.transform.position = Vector3.down * .25f;
                    road.transform.localScale = new Vector3(300, .5f, 1000);
                    road.GetComponent<Renderer>().material.color = new Color(.26f, .28f, .31f);
                    RenderSettings.ambientMode = AmbientMode.Flat;
                    RenderSettings.ambientLight = Color.gray;
                    var sun = new GameObject("Sun").AddComponent<Light>();
                    sun.type = LightType.Directional;
                    sun.transform.rotation = Quaternion.Euler(48, -32, 0);
                    sun.shadows = LightShadows.Soft;
                    camera = new GameObject("Camera").AddComponent<Camera>();
                    camera.tag = "MainCamera";
                    camera.gameObject.AddComponent<AudioListener>();
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = new Color(.54f,.67f,.8f);
                    camera.nearClipPlane = .03f;
                    camera.enabled = false;
                    Physics.SyncTransforms();
                    car = AudiE2.Spawn(Vector3.up * .5f, Quaternion.identity, null);
                    Require(car && car.physics && car.wheels.Length == 4, "Spawn failed");
                    audi = car.GetComponent<AudiE2>();
                    Require(audi, "Missing AudiE2");
                    car.playerControl = false;
                    car.occupied = true;
                    car.brake = 1;
                    car.Recovered += () => recovered = true;
                    break;
                case 1:
                    if (elapsed < 1.5f) return;
                    Require(car.GroundedWheelCount == 4, $"Grounded wheels {car.GroundedWheelCount}");
                    var voice = car.GetComponentInChildren<FiringOrderVoice>(true);
                    Require(voice && voice.CurrentPreset == FiringOrderNative.PresetAudiI5, "Missing Rally Five-cylinder");
                    Capture(0, new Vector3(-4,1.55f,5), 30);
                    Capture(1, new Vector3(4,1.55f,-5), 30);
                    Capture(2, new Vector3(-6, .55f, 0), 29);
                    car.brake = 0;
                    car.clutch = car.throttle = 1;
                    break;
                case 2:
                    Require(float.IsFinite(car.engineRpm + car.speedKmh + car.TurboBoost), "Invalid telemetry");
                    boost = Mathf.Max(boost, car.TurboBoost);
                    speed = Mathf.Max(speed, car.speedKmh);
                    if (elapsed < 5) return;
                    Debug.Log($"AudiSmoke speed={speed:F1} km/h boost={boost:F2} gear={car.currentGear}");
                    Require(speed > 20 && car.transform.position.z > 10 && boost > .2f, "Launch or boost failed");
                    car.throttle = 0;
                    car.brake = 1;
                    break;
                case 3:
                    if (elapsed < 6 && car.speedKmh > 2) return;
                    Strike();
                    Capture(3, new Vector3(-3, 2, 4), 38);
                    audi.Repair();
                    CheckRepair();
                    Strike();
                    recovered = false;
                    car.CommandSource = tick => new VehicleCommand { Tick = tick, Gear = -1, Recover = !recovered };
                    break;
                case 4:
                    if (elapsed < 2) return;
                    Require(recovered && car.GroundedWheelCount == 4, "Recovery failed");
                    CheckRepair();
                    Debug.Log("AudiSmoke PASS");
                    Finish(0);
                    return;
            }
            phase++;
            start = Time.fixedTime;
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            Finish(1);
        }
    }

    static void Strike()
    {
        audi.Impact(new Vector3(-.85f, .2f, 1.95f), 20f);
        Require(car.steeringPullDeg < 0 && car.power < 1 && car.gripScale < 1 &&
                car.frontAeroScale < 1 && car.rearAeroScale == 1, "Front impact response failed");
        audi.Impact(new Vector3(0, .4f, -1.9f), 20f);
        Require(car.rearAeroScale < .5f, "Wing damage failed");
    }

    static void CheckRepair() =>
        Require(car.power == 1 && car.gripScale == 1 && car.steeringPullDeg == 0 &&
                car.frontAeroScale == 1 && car.rearAeroScale == 1, "Damage persisted");

    static void Capture(int i, Vector3 offset, float fov)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        const int w = 720, h = 432;
        if (!sheet) sheet = new Texture2D(w * 2, h * 2, TextureFormat.RGB24, false);
        camera.transform.position = car.transform.TransformPoint(offset);
        camera.transform.LookAt(car.transform.TransformPoint(Vector3.up * .35f));
        camera.fieldOfView = fov;
        var prev = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(w,h,24);
        try
        {
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            sheet.ReadPixels(new Rect(0,0,w,h), w*(i%2), h*(1-i/2));
            Directory.CreateDirectory("Logs");
            File.WriteAllBytes("Logs/AudiSmoke.jpg", sheet.EncodeToJPG(92));
        }
        finally
        {
            RenderTexture.active = prev;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    static void Finish(int code)
    {
        SessionState.EraseBool(Pending);
        EditorApplication.update -= Tick;
        EditorApplication.Exit(code);
    }
}
