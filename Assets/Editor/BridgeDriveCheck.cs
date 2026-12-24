using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using CedarRally;

public static class BridgeDriveCheck
{
    static readonly System.Collections.Generic.List<string> failed = new System.Collections.Generic.List<string>();

    public static void Run()
    {
        failed.Clear();
        EditorSceneManager.OpenScene(AlliantTower.EditorTools.DowntownSceneBuilder.ScenePath);
        var template = GameObject.Find("Rally Car Blue");
        foreach (var other in Object.FindObjectsByType<RallyCar>(FindObjectsSortMode.None))
            other.gameObject.SetActive(false);
        var mode = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        try
        {
            foreach (float speed in new float[]{25,45,60})
                foreach (int sign in new int[]{1,-1})
                {
                    var eighth = new Vector3(.834f,0,.552f);
                    Trial(template, speed, sign, "SE-8th-west", new Vector3(218.34f,2.99f,-631.85f), eighth);
                    Trial(template, speed, sign, "SE-8th-east", new Vector3(313.22f,1.10f,-568.75f), eighth);
                    Trial(template, speed, sign, "SE-8th-west-inbound", new Vector3(213.79f,2.99f,-624.52f), eighth);
                    Trial(template, speed, sign, "SE-8th-east-inbound", new Vector3(306.12f,1.28f,-562.91f), eighth);
                    var sixteenth = new Vector3(.624f,0,.781f);
                    Trial(template, speed, sign, "SE-16th-west", new Vector3(732.59f,1.37f,-1139.19f), sixteenth);
                    Trial(template, speed, sign, "SE-16th-east", new Vector3(800.43f,-.37f,-1054.12f), sixteenth);
                    var grid = new Vector3(.79f,0,.61f);
                    Trial(template, speed, sign, "SE-2nd-west-skywalk", new Vector3(-10.2f,.34f,75.4f), grid);
                    Trial(template, speed, sign, "SE-2nd-east-skywalk", new Vector3(41,.5f,115), grid);
                    Trial(template, speed, sign, "SE-5th", new Vector3(185,-.35f,-220), grid);
                    var river = new Vector3(.597f,0,.802f);
                    Trial(template, speed, sign, "12th-SW", new Vector3(483.87f,3.60f,-1109.33f), river);
                    Trial(template, speed, sign, "12th-SE", new Vector3(629.46f,2.15f,-913.56f), river);
                    Trial(template, speed, sign, "12th-SW-inbound", new Vector3(477.7f,3.60f,-1104.8f), river);
                    Trial(template, speed, sign, "12th-SE-inbound", new Vector3(623.3f,2.15f,-909.1f), river);
                    Trial(template, speed, sign, "3rd", new Vector3(-135.62f,1.01f,-156.47f), new Vector3(.882f,0,.471f));
                    Trial(template, speed, sign, "1st", new Vector3(-365.27f,1.25f,-20.39f), new Vector3(.858245f,0,.51324f));
                    Trial(template, speed, sign, "2nd", new Vector3(-320.81f,.8f,-134.08f), new Vector3(.85581f,0,.51729f));
                    Trial(template, speed, sign, "4th-downtown", new Vector3(222.985f,.15f,-48.639f), new Vector3(.790415f,0,.612572f));
                    Trial(template, speed, sign, "4th-west", new Vector3(-850.587f,.46f,-644.162f), new Vector3(.901188f,0,.433429f));
                    Trial(template, speed, sign, "4th-east", new Vector3(1559.379f,9.46f,737.589f), new Vector3(.998949f,0,-.045839f));
                    Trial(template, speed, sign, "I380-NB-2ndSW", new Vector3(-675.6f,7.8f,-162.0f), new Vector3(0.0f,0,1.0f));
                    Trial(template, speed, sign, "I380-SB-2ndSW", new Vector3(-698.4f,7.4f,-177.0f), new Vector3(0.0f,0,1.0f));
                    Trial(template, speed, sign, "I380-NB-1stNE", new Vector3(48.0f,11.9f,470.0f), new Vector3(.61f,0,.79f));
                    Trial(template, speed, sign, "I380-SB-1stNE", new Vector3(36.0f,11.4f,495.0f), new Vector3(.61f,0,.79f));
                    Trial(template, speed, sign, "I380-seam-NB", new Vector3(-376.5f,7.2f,-804.7f), new Vector3(-.42f,0,.91f));
                    Trial(template, speed, sign, "I380-south-abut", new Vector3(-250.5f,11.0f,-1050.2f), new Vector3(-.36f,0,.93f));
                }
            foreach (float speed in new float[]{25,30})
                foreach (int sign in new int[]{1,-1})
                {
                    Trial(template, speed, sign, "I380-ramp-1stStE-off", new Vector3(-216.69f, 2.63f, 325.07f), new Vector3(-0.9061f, 0, -0.4230f));
                    Trial(template, speed, sign, "I380-ramp-1stStE-NB-on", new Vector3(-187.81f, 5.80f, 286.76f), new Vector3(0.9193f, 0, 0.3936f));
                    Trial(template, speed, sign, "I380-ramp-1stStE-SB-on", new Vector3(-290.26f, 10.90f, 279.38f), new Vector3(-0.8243f, 0, -0.5661f));
                    Trial(template, speed, sign, "I380-ramp-1stStE-SB-approach", new Vector3(-111.19f, 2.55f, 404.18f), new Vector3(-0.8672f, 0, -0.4979f));
                    Trial(template, speed, sign, "I380-ramp-1stAveW-NB-embank", new Vector3(-570.58f, 7.20f, 52.42f), new Vector3(0.5800f, 0, 0.8146f));
                    Trial(template, speed, sign, "I380-ramp-1stAveW-NB-abut", new Vector3(-529.64f, 9.16f, 101.97f), new Vector3(0.7064f, 0, 0.7078f));
                    Trial(template, speed, sign, "I380-ramp-1stStW-off", new Vector3(-633.04f, 5.52f, -31.61f), new Vector3(0.4050f, 0, 0.9143f));
                    Trial(template, speed, sign, "I380-ramp-1stAveW-SB-mid", new Vector3(-693.45f, 7.80f, -9.13f), new Vector3(-0.5333f, 0, -0.8459f));
                    Trial(template, speed, sign, "I380-ramp-1stAveW-SB-abut", new Vector3(-720.88f, 4.99f, -54.45f), new Vector3(-0.4907f, 0, -0.8713f));
                    Trial(template, speed, sign, "I380-ramp-5thAveSW-off-start", new Vector3(-248.81f, 11.19f, -1049.36f), new Vector3(-0.1664f, 0, 0.9861f));
                    Trial(template, speed, sign, "I380-ramp-5thAveSW-off-mid", new Vector3(-288.45f, 9.80f, -934.36f), new Vector3(-0.3835f, 0, 0.9235f));
                    Trial(template, speed, sign, "I380-ramp-5thAveSW-off-end", new Vector3(-316.86f, 6.47f, -865.90f), new Vector3(-0.3806f, 0, 0.9247f));
                    Trial(template, speed, sign, "I380-ramp-5thAveSW-on-abut", new Vector3(-373.54f, 7.76f, -893.13f), new Vector3(0.5462f, 0, -0.8376f));
                }
        }
        finally { Physics.simulationMode = mode; }
        if (failed.Count > 0) throw new System.Exception(failed.Count + " bridge trials failed: " + string.Join("; ", failed));
    }

    static void Trial(GameObject template, float speed, int sign, string avenue, Vector3 mark, Vector3 heading)
    {
        bool graded = avenue.StartsWith("12th") || avenue.StartsWith("SE-") || avenue.StartsWith("I380-");
        var axis = heading.normalized * sign;
        var start = mark - 14*axis + Vector3.up * RallyCarSpawner.RideHeight;
        var castOrigin = new Vector3(start.x, Mathf.Max(start.y + 4f, mark.y + 6f), start.z);
        // the car stands on the highest road surface there, not the one buried under it
        var bestY = float.MinValue;
        RaycastHit bestHit = default;
        foreach (var hit in Physics.RaycastAll(castOrigin, Vector3.down, 14f))
            if (hit.collider.name.StartsWith("Roads") || hit.collider.name == "Landscape I-380 Asphalt")
            {
                if (Mathf.Abs(hit.point.y - mark.y) <= 1.5f && hit.point.y > bestY)
                {
                    bestY = hit.point.y;
                    bestHit = hit;
                }
            }
        if (bestY == float.MinValue) { failed.Add($"{avenue} speed={speed} dir={sign} missing starting surface"); Debug.Log("BridgeFail " + failed[failed.Count - 1]); return; }
        start.y = bestHit.point.y + RallyCarSpawner.RideHeight;
        // Start on the grade with the velocity tangent to the road.
        var up = graded ? bestHit.normal : Vector3.up;
        var forward = Vector3.ProjectOnPlane(axis,up).normalized;
        var go = Object.Instantiate(template,start,Quaternion.LookRotation(forward,up));
        go.SetActive(true);
        var car = go.GetComponent<RallyCar>();
        car.playerControl = false;
        car.occupied = true;
        var rb = go.GetComponent<Rigidbody>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(RallyCar).GetMethod("Start",flags).Invoke(car,null);
        var step = typeof(RallyCar).GetMethod("FixedUpdate",flags);
        Physics.SyncTransforms();
        rb.linearVelocity = forward*speed;
        float minY = 100, maxY = -100, distance = 0;
        int airborne = 0;
        for(int i=0; i<120 && distance<30; i++)
        {
            step.Invoke(car,null);
            Physics.Simulate(Time.fixedDeltaTime);
            distance = Vector3.Dot(rb.position-start,axis);
            minY = Mathf.Min(minY,rb.position.y);
            maxY = Mathf.Max(maxY,rb.position.y);
            if(car.GroundedWheelCount==0) airborne++;
        }
        Debug.Log($"BridgeTrial {avenue} initial={speed} dir={sign} travel={distance:F2} minY={minY:F3} maxY={maxY:F3} airborneSteps={airborne}");
        Object.DestroyImmediate(go);
        float minLimit = avenue.StartsWith("I380-ramp-") ? mark.y - 2.2f : (graded ? mark.y - 1.1f : mark.y - .35f);
        if(distance<30 || (graded && airborne>3) || minY<minLimit) { failed.Add($"{avenue} speed={speed} dir={sign} travel={distance:F1} minY={minY:F2} (limit {minLimit:F2}) airborne={airborne}"); Debug.Log("BridgeFail " + failed[failed.Count - 1]); }
    }
}
