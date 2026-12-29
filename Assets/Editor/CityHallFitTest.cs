using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Non-destructive Step 1 fit test for GitHub #38: aligns the walls-only 4-floor City Hall
    /// interior (cityhall-interior/unity/Assets/Resources/floor0..3.json) against CRBoom's
    /// "Cedar Rapids City Hall" shell in DowntownWalk.unity without saving or copying assets.
    /// </summary>
    public static class CityHallFitTest
    {
        const string ScenePath = "Assets/DowntownWalk/DowntownWalk.unity";
        const float BaseYaw = 232.6f; // +X = AlongYaw 322.6 (NW), +Z = 232.6 (SW into building)
        const float CorniceY = 14.6f;

        // Hardcoded from CampaignPlaces.cs (internal static class Places)
        static readonly Vector3 CityHallFront = new(-128.8f, 0.46f, 55.9f);
        static readonly Vector3 CityDoor = new(-127.78f, 0.48f, 54.57f);
        static readonly Vector3 MayorAtDoor = new(-127.4f, 0.46f, 55.71f);
        static readonly Vector3 ScaffoldFoot = new(-130.1f, 1.8f, 59.3f);
        static readonly Vector3[] CampaignCameras =
        {
            new(-126.65f, 2.06f, 53.34f),
            new(-133.76f, 4.76f, 62.62f),
            new(-131.75f, 9.9f, 60f),
            new(-132.15f, 17.4f, 59.7f),
            new(-150.25f, 17.4f, 39.36f),
        };

        static readonly HashSet<string> OverlayMats = new()
        {
            "limestone", "cream", "glass", "roof", "terrazzo", "tread"
        };

        static readonly Color[] FloorColors =
        {
            new(0.0f, 0.85f, 1.0f, 1f),   // F0 Basement: Cyan
            new(0.25f, 1.0f, 0.25f, 1f),  // F1: Lime
            new(1.0f, 0.92f, 0.1f, 1f),   // F2: Yellow
            new(1.0f, 0.2f, 0.85f, 1f),   // F3: Magenta
        };
        static readonly Color GlassColor = new(1.0f, 0.32f, 0.05f, 1f);

        [Serializable] class PartData { public string mat; public float[] v; }
        [Serializable] class DoorData { public float y, hx, hz, cx, cz, ox, oz, width; public string style; }
        [Serializable] class RoomData { public string name, number; public int floor; public float x, z; }
        [Serializable] class PathData { public float[] p; }
        [Serializable] class SpotData { public float x, y, z; public string kind; }
        [Serializable] class FloorData
        {
            public int floor;
            public float y, doorHeight;
            public PartData[] parts;
            public DoorData[] doors;
            public RoomData[] rooms;
            public PathData[] rails;
            public SpotData[] lights;
        }

        public static void Run()
        {
            try
            {
                Execute();
                Debug.Log("[CityHallFitTest] PASS");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static void Execute()
        {
            var sb = new StringBuilder();
            void Log(string s)
            {
                sb.AppendLine(s);
                Debug.Log("[CityHallFitTest] " + s);
            }

            string workspaceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            string resDir = Path.Combine(workspaceRoot, "cityhall-interior", "unity", "Assets", "Resources");
            string outDir = Path.Combine(workspaceRoot, ".work", "harness", "cityhall-fit");
            string reportPath = Path.Combine(workspaceRoot, ".work", "harness", "cityhall-fit-report.txt");
            Directory.CreateDirectory(outDir);

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var building = Object.FindObjectsByType<BreakableBuilding>()
                .FirstOrDefault(b => b.name == "Cedar Rapids City Hall");
            if (!building) throw new Exception("Could not find BreakableBuilding 'Cedar Rapids City Hall'");

            var shellFilter = building.GetComponent<MeshFilter>();
            var shellRenderer = building.GetComponent<MeshRenderer>();
            if (!shellFilter || !shellFilter.sharedMesh)
                throw new Exception("City Hall has no MeshFilter/sharedMesh");
            var shellMesh = shellFilter.sharedMesh;
            if (!shellMesh.isReadable)
                throw new Exception("City Hall mesh is not readable");

            var sbBounds = shellRenderer.bounds;
            Log("=== CRBOOM SHELL DIAGNOSTICS ===");
            Log($"Scene: {ScenePath} (read-only, never saved)");
            Log($"Object: {building.name} pos={building.transform.position} rot={building.transform.eulerAngles} scale={building.transform.lossyScale}");
            Log($"streetY={building.streetY:F3}  bounds.min={sbBounds.min:F3}  bounds.max={sbBounds.max:F3}  size={sbBounds.size:F3}");
            Log($"Shell mesh: '{shellMesh.name}' verts={shellMesh.vertexCount} subMeshes={shellMesh.subMeshCount} readable={shellMesh.isReadable}");
            var shellMats = shellRenderer.sharedMaterials;
            Log($"Shell materials ({shellMats.Length}): {string.Join(", ", shellMats.Select(m => m ? $"{m.name}({m.shader?.name})" : "null"))}");
            Log($"details={(building.details ? $"{building.details.name} bounds={building.details.bounds.min:F2}..{building.details.bounds.max:F2}" : "none")}");
            Log($"core={(building.core ? building.core.name : "none")} footprint={(building.footprint ? building.footprint.name : "none")} coreBottom={building.coreBottom:F3}");

            if (building.interior)
            {
                var bi = building.interior;
                int roomCount = bi.at != null ? bi.at.Length : 0;
                Log($"Existing BuildingInterior: '{bi.name}' rooms={roomCount} roomsRenderer={(bi.rooms ? bi.rooms.name : "none")} furnRenderer={(bi.furniture ? bi.furniture.name : "none")}");
                if (bi.at != null && bi.at.Length > 0)
                {
                    var yGroups = bi.at.GroupBy(p => Mathf.Round(p.y * 2f) / 2f).OrderBy(g => g.Key)
                        .Select(g => $"{g.Key:F1}m(n={g.Count()})");
                    Log($"Existing BuildingInterior room Y-levels: {string.Join(", ", yGroups)}");
                }
            }
            else Log("Existing BuildingInterior: none");

            // Check shell vertices in base frame
            var worldVerts = shellMesh.vertices.Select(v => building.transform.TransformPoint(v)).ToArray();
            var wallVerts = worldVerts.Where(v => v.y >= building.streetY + 1.0f && v.y <= sbBounds.max.y - 0.5f).ToArray();
            if (wallVerts.Length < 10)
                throw new Exception($"Too few shell wall vertices ({wallVerts.Length})");

            // Fit exact yaw from straight front (NE) wall vertices
            Vector2 BaseUV(Vector3 p)
            {
                var u = Fwd(BaseYaw + 90f); // 322.6 NW
                var w = Fwd(BaseYaw);       // 232.6 SW into building
                return new Vector2(p.x * u.x + p.z * u.y, p.x * w.x + p.z * w.y);
            }
            var baseUVs = wallVerts.Select(BaseUV).ToArray();
            float baseMinV = baseUVs.Min(q => q.y);
            var frontPts = baseUVs.Where(q => q.y < baseMinV + 0.6f).ToArray();
            float fitYaw = BaseYaw;
            float slope = 0f;
            if (frontPts.Length >= 4)
            {
                float meanU = frontPts.Average(q => q.x);
                float meanV = frontPts.Average(q => q.y);
                float num = 0f, den = 0f;
                foreach (var q in frontPts)
                {
                    float du = q.x - meanU;
                    num += du * (q.y - meanV);
                    den += du * du;
                }
                if (den > 1f)
                {
                    slope = num / den;
                    // d/dyaw Fwd(yaw+90) = -Fwd(yaw), so rotating +X toward +Z by atan(slope) requires -atan(slope)
                    float deltaDeg = -Mathf.Atan(slope) * Mathf.Rad2Deg;
                    fitYaw = BaseYaw + deltaDeg;
                }
            }
            Log($"Yaw fit: BaseYaw={BaseYaw:F3} frontPts={frontPts.Length} slope={slope:F6} -> fitYaw={fitYaw:F3} (delta={fitYaw - BaseYaw:F3} deg)");

            Vector2 uDir = Fwd(fitYaw + 90f); // NW along front facade
            Vector2 vDir = Fwd(fitYaw);       // SW into building
            Vector2 Proj(Vector3 p) => new(p.x * uDir.x + p.z * uDir.y, p.x * vDir.x + p.z * vDir.y);
            Vector3 Unproj(float u, float v, float y) => new(uDir.x * u + vDir.x * v, y, uDir.y * u + vDir.y * v);

            var fitUVs = wallVerts.Select(Proj).ToArray();
            float uMin = fitUVs.Min(q => q.x), uMax = fitUVs.Max(q => q.x);
            float vMin = fitUVs.Min(q => q.y), vMax = fitUVs.Max(q => q.y);
            float vFront = vMin;
            float vRear = vMax;
            float shellW = uMax - uMin, shellD = vMax - vMin;
            Log($"Shell wall footprint (fitYaw frame): u=[{uMin:F3}, {uMax:F3}] ({shellW:F3}m / {shellW / 0.3048f:F2}ft), v=[{vMin:F3}, {vMax:F3}] ({shellD:F3}m / {shellD / 0.3048f:F2}ft)");

            // Check upper-storey rear wall profile (1m u-bins) for the two river-side light courts
            var upperVerts = worldVerts.Where(v => v.y >= building.streetY + 5.0f && v.y <= sbBounds.max.y - 1.5f).Select(Proj).ToArray();
            Log("=== SHELL LIGHT COURT PROFILE (1m u-bins, upper walls) ===");
            var shellCourtBins = new List<(float uRel, float maxVRel)>();
            for (int b = 0; b <= Mathf.CeilToInt(shellW); b++)
            {
                float lo = uMin + b, hi = lo + 1f;
                var inBin = upperVerts.Where(q => q.x >= lo && q.x < hi).ToArray();
                if (inBin.Length > 0)
                {
                    float mv = inBin.Max(q => q.y) - vFront;
                    shellCourtBins.Add((b + 0.5f, mv));
                }
            }
            var shellCourtRanges = SummarizeCourts(shellCourtBins, shellD);
            foreach (var r in shellCourtRanges) Log("  Shell court: " + r);

            // Inspect shell details / window submeshes vertical bands
            Log("=== SHELL DETAILS / WINDOW Y-BANDS ===");
            if (building.details && building.details.TryGetComponent<MeshFilter>(out var df) && df.sharedMesh && df.sharedMesh.isReadable)
            {
                var dm = df.sharedMesh;
                var dMats = building.details.sharedMaterials;
                Log($"details mesh '{dm.name}' verts={dm.vertexCount} subMeshes={dm.subMeshCount} mats={string.Join(", ", dMats.Select(m => m ? m.name : "null"))}");
                var dVerts = dm.vertices.Select(v => building.details.transform.TransformPoint(v)).ToArray();
                Log(FormatHistogramY("details all verts", dVerts, building.streetY, sbBounds.max.y));
            }
            for (int s = 0; s < shellMesh.subMeshCount; s++)
            {
                var matName = s < shellMats.Length && shellMats[s] ? shellMats[s].name : $"sub{s}";
                var tris = shellMesh.GetTriangles(s);
                var ys = tris.Distinct().Select(i => worldVerts[i].y).ToArray();
                if (ys.Length > 0)
                    Log($"  shell submesh {s} '{matName}': tris={tris.Length / 3} Y=[{ys.Min():F3}, {ys.Max():F3}]");
            }

            // Basement / ground collider raycast check
            Log("=== BASEMENT / GROUND COLLIDER CHECK ===");
            int hits = 0, totalRays = 0;
            var hitCounts = new Dictionary<string, (int n, float minY, float maxY)>();
            for (int ix = 0; ix < 5; ix++)
            {
                for (int iz = 0; iz < 3; iz++)
                {
                    float u = Mathf.Lerp(uMin + 4f, uMax - 4f, ix / 4f);
                    float v = Mathf.Lerp(vMin + 4f, vMax - 4f, iz / 2f);
                    var origin = Unproj(u, v, building.streetY + 10f);
                    totalRays++;
                    var allHits = Physics.RaycastAll(origin, Vector3.down, 30f, ~0, QueryTriggerInteraction.Ignore)
                        .Where(h => !IsBuildingCollider(h.collider, building))
                        .OrderByDescending(h => h.point.y)
                        .ToArray();
                    if (allHits.Length > 0)
                    {
                        hits++;
                        var h = allHits[0];
                        string key = $"{h.collider.name} ({h.collider.GetType().Name})";
                        if (!hitCounts.TryGetValue(key, out var rec)) rec = (0, h.point.y, h.point.y);
                        rec.n++;
                        rec.minY = Mathf.Min(rec.minY, h.point.y);
                        rec.maxY = Mathf.Max(rec.maxY, h.point.y);
                        hitCounts[key] = rec;
                    }
                }
            }
            Log($"Non-building ground hits: {hits}/{totalRays} sample points inside City Hall footprint");
            foreach (var kv in hitCounts)
                Log($"  Collider '{kv.Key}': hits={kv.Value.n} Y=[{kv.Value.minY:F3}, {kv.Value.maxY:F3}]");

            // Load floor0..3.json directly from disk
            Log("=== INTERIOR JSON MEASUREMENTS ===");
            var floors = new FloorData[4];
            for (int i = 0; i < 4; i++)
            {
                string jsonPath = Path.Combine(resDir, $"floor{i}.json");
                if (!File.Exists(jsonPath)) throw new Exception($"Missing {jsonPath}");
                floors[i] = JsonUtility.FromJson<FloorData>(File.ReadAllText(jsonPath));
                var glass = floors[i].parts.FirstOrDefault(p => p.mat == "glass");
                var lim = floors[i].parts.FirstOrDefault(p => p.mat == "limestone");
                var roof = floors[i].parts.FirstOrDefault(p => p.mat == "roof");
                string gStr = glass != null ? RangeY(glass.v) : "none";
                string lStr = lim != null ? RangeXYZ(lim.v) : "none";
                string rStr = roof != null ? RangeY(roof.v) : "none";
                Log($"floor{i}: y={floors[i].y:F3} doorH={floors[i].doorHeight:F3} glassY={gStr} roofY={rStr}");
                Log($"  limestone: {lStr}");
            }

            // Measure floor2 limestone outline (matches upper-storey footprint cleanly without apron/porch overhangs)
            var f2Lim = floors[2].parts.First(p => p.mat == "limestone").v;
            float ixMin = float.MaxValue, ixMax = float.MinValue, izMin = float.MaxValue, izMax = float.MinValue;
            var f2Pts = new List<Vector2>();
            for (int k = 0; k < f2Lim.Length; k += 3)
            {
                float x = f2Lim[k], z = f2Lim[k + 2];
                if (x < ixMin) ixMin = x; if (x > ixMax) ixMax = x;
                if (z < izMin) izMin = z; if (z > izMax) izMax = z;
                f2Pts.Add(new Vector2(x, z));
            }
            float intW = ixMax - ixMin, intD = izMax - izMin;
            Log($"Interior floor2 limestone: X=[{ixMin:F3}, {ixMax:F3}] ({intW:F3}m / {intW / 0.3048f:F2}ft), Z=[{izMin:F3}, {izMax:F3}] ({intD:F3}m / {intD / 0.3048f:F2}ft)");

            var intCourtBins = new List<(float uRel, float maxVRel)>();
            for (int b = 0; b <= Mathf.CeilToInt(intW); b++)
            {
                float lo = ixMin + b, hi = lo + 1f;
                var inBin = f2Pts.Where(q => q.x >= lo && q.x < hi).ToArray();
                if (inBin.Length > 0)
                    intCourtBins.Add((b + 0.5f, inBin.Max(q => q.y) - izMin));
            }
            foreach (var r in SummarizeCourts(intCourtBins, intD)) Log("  Interior court: " + r);

            // Compute fit offset: center X to shell u-center, align front face Z=izMin to shell vFront
            float intCenterX = (ixMin + ixMax) * 0.5f;
            float shellCenterU = (uMin + uMax) * 0.5f;
            float uOrigin = shellCenterU - intCenterX;
            float vOrigin = vFront - izMin;

            float yAtDoor = CityDoor.y;
            float yWithSteps = building.streetY + 1.05f;
            float f3RoofLocalTop = MaxY(floors[3].parts.First(p => p.mat == "roof").v);

            Vector3 originDoor = Unproj(uOrigin, vOrigin, yAtDoor);
            Vector3 originSteps = Unproj(uOrigin, vOrigin, yWithSteps);
            Quaternion fitRot = Quaternion.Euler(0f, fitYaw, 0f);

            Log("=== FIT TRANSFORM & RESIDUALS ===");
            Log($"fitYaw = {fitYaw:F3} deg (baseYaw={BaseYaw:F3}, delta={fitYaw - BaseYaw:F3})");
            Log($"Origin (yAtDoor={yAtDoor:F3}):     {originDoor:F3}");
            Log($"Origin (yWithSteps={yWithSteps:F3}):  {originSteps:F3}");
            Log($"Wall deltas (interior - shell): Front NE=0.000m (aligned), Rear SW={intD - shellD:+0.000;-0.000}m, SE={(intCenterX - ixMin) - (shellCenterU - uMin):+0.000;-0.000}m, NW={(ixMax - intCenterX) - (uMax - shellCenterU):+0.000;-0.000}m");
            Log($"Total footprint diff: Width={intW - shellW:+0.000;-0.000}m, Depth={intD - shellD:+0.000;-0.000}m");

            // Check 100B vestibule & entrance doors vs CityDoor
            var vest = floors[1].rooms.FirstOrDefault(r => r.number == "100B");
            if (vest != null)
            {
                Vector3 vestWorld = originSteps + fitRot * new Vector3(vest.x, 0f, vest.z);
                Vector3 dDoor = vestWorld - CityDoor;
                Vector2 cdUV = Proj(CityDoor);
                Log($"100B Vestibule local=({vest.x:F3}, {vest.z:F3}) worldXZ=({vestWorld.x:F3}, {vestWorld.z:F3}) vs CityDoor=({CityDoor.x:F3}, {CityDoor.z:F3})");
                Log($"  delta(100B - CityDoor): dX={dDoor.x:+0.000;-0.000} dZ={dDoor.z:+0.000;-0.000} horiz={new Vector2(dDoor.x, dDoor.z).magnitude:F3}m");
                Log($"  CityDoor in interior local (x,z): ({cdUV.x - uOrigin:F3}, {cdUV.y - vOrigin:F3})");
            }
            var mainEntrances = floors[1].doors.Where(d => d.style == "entrance" && d.hz < 3.0f && d.hx > 24f && d.hx < 36f).ToArray();
            if (mainEntrances.Length > 0)
                Log($"Front main entrance leaf count={mainEntrances.Length}, x=[{mainEntrances.Min(d => d.hx):F2}..{mainEntrances.Max(d => d.hx):F2}], z=[{mainEntrances.Min(d => d.hz):F2}..{mainEntrances.Max(d => d.hz):F2}]");

            // Vertical height comparison table
            Log("=== VERTICAL COMPARISON ===");
            Log($"CRBoom: streetY={building.streetY:F3} CityDoor.y={CityDoor.y:F3} CorniceY={CorniceY:F3} shellMinY={sbBounds.min.y:F3} shellMaxY={sbBounds.max.y:F3}");
            foreach (var (label, baseY) in new[] { ("yAtDoor", yAtDoor), ("yWithSteps", yWithSteps) })
            {
                Log($"Candidate {label} (F1 finish = {baseY:F3}m):");
                for (int i = 0; i < 4; i++)
                {
                    var gv = floors[i].parts.FirstOrDefault(p => p.mat == "glass")?.v;
                    string gBand = gv != null ? $"glass=[{baseY + MinY(gv):F2}..{baseY + MaxY(gv):F2}]" : "glass=none";
                    Log($"  F{i}: floor={baseY + floors[i].y:F2}m  {gBand}");
                }
                Log($"  F3 roof top = {baseY + f3RoofLocalTop:F2}m  (vs CorniceY {CorniceY:F2}m => {baseY + f3RoofLocalTop - CorniceY:+0.00;-0.00}m; vs shellMaxY {sbBounds.max.y:F2}m => {baseY + f3RoofLocalTop - sbBounds.max.y:+0.00;-0.00}m)");
            }

            // Transform campaign anchors into interior local frame
            Log("=== CAMPAIGN ANCHORS IN INTERIOR LOCAL (yWithSteps) ===");
            void LogAnchor(string name, Vector3 w)
            {
                Vector3 loc = Quaternion.Inverse(fitRot) * (w - originSteps);
                Log($"  {name,-14} world=({w.x,7:F2}, {w.y,5:F2}, {w.z,6:F2}) -> local=({loc.x,6:F2}, {loc.y,6:F2}, {loc.z,6:F2})");
            }
            LogAnchor("CityHallFront", CityHallFront);
            LogAnchor("CityDoor", CityDoor);
            LogAnchor("MayorAtDoor", MayorAtDoor);
            LogAnchor("ScaffoldFoot", ScaffoldFoot);
            for (int i = 0; i < CampaignCameras.Length; i++) LogAnchor($"Camera0{i + 1}", CampaignCameras[i]);

            // Build overlays & capture 10 shots
            GameObject overlayDoor = null, overlaySteps = null, markers = null, lightGo = null;
            Camera cam = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            var savedShellMats = shellRenderer.sharedMaterials;
            var savedDetailMats = building.details ? building.details.sharedMaterials : null;
            bool savedIntRooms = building.interior && building.interior.rooms && building.interior.rooms.enabled;
            bool savedIntFurn = building.interior && building.interior.furniture && building.interior.furniture.enabled;
            var tempMats = new List<Material>();
            var tempMeshes = new List<Mesh>();

            try
            {
                overlayDoor = BuildOverlay("Overlay_yDoor", floors, originDoor, fitRot, tempMats, tempMeshes);
                overlaySteps = BuildOverlay("Overlay_ySteps", floors, originSteps, fitRot, tempMats, tempMeshes);
                markers = BuildMarkers(tempMats);

                // Clone ghosted Standard transparent materials so windows remain visible
                var ghostShellMats = savedShellMats.Select(m => MakeGhost(m, 0.36f, tempMats)).ToArray();
                var ghostDetailMats = savedDetailMats != null ? savedDetailMats.Select(m => MakeGhost(m, 0.45f, tempMats)).ToArray() : null;

                // Soft fill light so every elevation is legible
                lightGo = new GameObject("FitTestFillLight");
                var dl = lightGo.AddComponent<Light>();
                dl.type = LightType.Directional;
                dl.intensity = 1.0f;
                dl.color = Color.white;
                dl.transform.rotation = Quaternion.Euler(45f, 30f, 0f);

                const int W = 1280, H = 720;
                cam = new GameObject("FitTestCam").AddComponent<Camera>();
                cam.enabled = false;
                cam.nearClipPlane = 0.2f;
                cam.farClipPlane = 400f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.11f, 0.13f, 0.17f, 1f);
                rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                Vector3 center = Unproj(shellCenterU, (vMin + vMax) * 0.5f, building.streetY + 6.5f);
                Vector3 fwdOut = new(-vDir.x, 0f, -vDir.y); // NE out front
                Vector3 fwdIn = new(vDir.x, 0f, vDir.y);    // SW river side
                Vector3 rightNW = new(uDir.x, 0f, uDir.y);  // NW along 1st St
                Vector3 leftSE = -rightNW;

                void SetState(bool ghost, bool showDoor, bool showSteps, bool hideProcInterior)
                {
                    overlayDoor.SetActive(showDoor);
                    overlaySteps.SetActive(showSteps);
                    shellRenderer.sharedMaterials = ghost ? ghostShellMats : savedShellMats;
                    if (building.details && ghostDetailMats != null)
                        building.details.sharedMaterials = ghost ? ghostDetailMats : savedDetailMats;
                    if (building.interior)
                    {
                        if (building.interior.rooms) building.interior.rooms.enabled = hideProcInterior ? false : savedIntRooms;
                        if (building.interior.furniture) building.interior.furniture.enabled = hideProcInterior ? false : savedIntFurn;
                    }
                }

                void Shot(string file, Vector3 pos, Vector3 target, bool ortho, float sizeOrFov)
                {
                    cam.orthographic = ortho;
                    if (ortho) cam.orthographicSize = sizeOrFov; else cam.fieldOfView = sizeOrFov;
                    cam.transform.position = pos;
                    cam.transform.LookAt(target, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
                }

                // 1 & 2: Opaque shell overviews
                SetState(false, false, true, true);
                Shot("01_overview_ne_nw_solid.png", center + fwdOut * 42f + rightNW * 48f + Vector3.up * 22f, center, false, 40f);
                Shot("02_overview_sw_se_solid.png", center + fwdIn * 44f + leftSE * 48f + Vector3.up * 22f, center, false, 40f);

                // 3 & 4: Ortho front NE elevations (yAtDoor vs yWithSteps)
                SetState(true, true, false, true);
                Shot("03_front_elev_y_door.png", center + fwdOut * 65f, center, true, 16f);

                SetState(true, false, true, true);
                Shot("04_front_elev_y_steps.png", center + fwdOut * 65f, center, true, 16f);

                // 5: Rear SW river elevation
                Shot("05_rear_elev_river.png", center + fwdIn * 65f, center, true, 16f);

                // 6: SE end elevation
                Shot("06_se_end_elev.png", center + leftSE * 65f, center, true, 16f);

                // 7: NW end elevation
                Shot("07_nw_end_elev.png", center + rightNW * 65f, center, true, 16f);

                // 8: Top-down ortho plan
                cam.orthographic = true;
                cam.orthographicSize = 24f;
                cam.transform.position = center + Vector3.up * 80f;
                cam.transform.LookAt(center, rightNW);
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, "08_top_plan_ortho.png"), tex.EncodeToPNG());

                // 9: Eye-level front door closeup
                Vector3 doorEye = CityDoor + fwdOut * 11f + Vector3.up * 2.1f;
                Shot("09_front_door_closeup.png", doorEye, CityDoor + fwdIn * 2f + Vector3.up * 1.4f, false, 45f);

                // 10: Low-angle basement cutaway showing ground vs F0 cyan walls
                Vector3 baseTarget = center + Vector3.down * 6.5f;
                Shot("10_basement_cutaway.png", baseTarget + fwdOut * 42f + leftSE * 36f + Vector3.down * 3f, baseTarget, false, 45f);
            }
            finally
            {
                RenderTexture.active = null;
                if (cam) { cam.targetTexture = null; Object.DestroyImmediate(cam.gameObject); }
                if (rt) RenderTexture.ReleaseTemporary(rt);
                if (tex) Object.DestroyImmediate(tex);
                shellRenderer.sharedMaterials = savedShellMats;
                if (building.details && savedDetailMats != null) building.details.sharedMaterials = savedDetailMats;
                if (building.interior)
                {
                    if (building.interior.rooms) building.interior.rooms.enabled = savedIntRooms;
                    if (building.interior.furniture) building.interior.furniture.enabled = savedIntFurn;
                }
                if (overlayDoor) Object.DestroyImmediate(overlayDoor);
                if (overlaySteps) Object.DestroyImmediate(overlaySteps);
                if (markers) Object.DestroyImmediate(markers);
                if (lightGo) Object.DestroyImmediate(lightGo);
                foreach (var m in tempMats) if (m) Object.DestroyImmediate(m);
                foreach (var mesh in tempMeshes) if (mesh) Object.DestroyImmediate(mesh);
            }

            File.WriteAllText(reportPath, sb.ToString());
            Log($"Saved report -> {reportPath}");
            Log($"Saved 10 PNGs -> {outDir}");
        }

        public static void ReplacePreview()
        {
            try
            {
                ExecuteReplacePreview();
                Debug.Log("[CityHallReplacePreview] PASS");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static void ExecuteReplacePreview()
        {
            var sb = new StringBuilder();
            void Log(string s)
            {
                sb.AppendLine(s);
                Debug.Log("[CityHallReplacePreview] " + s);
            }

            string workspaceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            string resDir = Path.Combine(workspaceRoot, "cityhall-interior", "unity", "Assets", "Resources");
            string texDir = Path.Combine(resDir, "Materials", "tex");
            string outDir = Path.Combine(workspaceRoot, ".work", "harness", "cityhall-replace");
            string reportPath = Path.Combine(workspaceRoot, ".work", "harness", "cityhall-replace-report.txt");
            Directory.CreateDirectory(outDir);

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var building = Object.FindObjectsByType<BreakableBuilding>()
                .FirstOrDefault(b => b.name == "Cedar Rapids City Hall");
            if (!building) throw new Exception("Could not find BreakableBuilding 'Cedar Rapids City Hall'");

            var shellRenderer = building.GetComponent<MeshRenderer>();
            var shellCollider = building.GetComponent<MeshCollider>();

            // Measured horizontal alignment from Step 1 fit test
            const float fitYaw = 232.555f;
            Quaternion fitRot = Quaternion.Euler(0f, fitYaw, 0f);
            Vector2 uDir = Fwd(fitYaw + 90f); // NW along 1st St SE
            Vector2 vDir = Fwd(fitYaw);       // SW into building toward river
            Vector3 fwdOut = new(-vDir.x, 0f, -vDir.y);
            Vector3 fwdIn = new(vDir.x, 0f, vDir.y);
            Vector3 rightNW = new(uDir.x, 0f, uDir.y);
            Vector3 leftSE = -rightNW;

            const float originX = -111.090f, originZ = 31.837f;

            // Sample CRBoom sidewalk ground Y at CityHallFront (ignoring City Hall itself)
            float SampleGround(Vector3 xz, out string hitName)
            {
                var hits = Physics.RaycastAll(new Vector3(xz.x, 40f, xz.z), Vector3.down, 80f, ~0, QueryTriggerInteraction.Ignore)
                    .Where(h => !IsBuildingCollider(h.collider, building))
                    .OrderByDescending(h => h.point.y)
                    .ToArray();
                if (hits.Length > 0)
                {
                    hitName = hits[0].collider.name;
                    return hits[0].point.y;
                }
                hitName = "(no hit)";
                return float.NaN;
            }

            float sidewalkY = SampleGround(CityHallFront, out string swHit);
            if (float.IsNaN(sidewalkY)) sidewalkY = 0.48f;
            // New building exterior ground G = -1.05m in local space (6 steps up to F1 floor at 0m)
            float originY = sidewalkY + 1.05f;
            Vector3 origin = new(originX, originY, originZ);

            Log("=== REPLACEMENT PLACEMENT ===");
            Log($"Scene: {ScenePath} (read-only, never saved)");
            Log($"fitYaw={fitYaw:F3} deg  origin=({origin.x:F3}, {origin.y:F3}, {origin.z:F3})");
            Log($"sidewalkY at CityHallFront={sidewalkY:F3}m (hit '{swHit}')  new G (steps bottom)={originY - 1.05f:F3}m");
            Log($"F0={originY - 3.2585f:F3}m  F1={originY:F3}m  F2={originY + 4.459f:F3}m  F3={originY + 8.232f:F3}m  Roof={originY + 13.282f:F3}m (vs CorniceY {CorniceY:F2}m => {(originY + 13.282f) - CorniceY:+0.00;-0.00}m)");

            // Check ground height at all 4 exterior entrances
            Log("=== EXTERIOR ENTRANCE GROUND CHECK ===");
            var entrances = new (string name, Vector3 localXZ)[]
            {
                ("100B Front (1st St SE)", new Vector3(29.97f, 0f, -2.5f)),
                ("100A SE end steps",      new Vector3(-2.0f,  0f,  3.25f)),
                ("100C NW end steps",      new Vector3(61.8f,  0f,  3.25f)),
                ("125 Rear (River side)",  new Vector3(28.73f, 0f, 30.5f)),
            };
            float stepsBottomY = originY - 1.05f;
            foreach (var (name, loc) in entrances)
            {
                Vector3 wp = origin + fitRot * loc;
                float gy = SampleGround(wp, out string hName);
                string delta = float.IsNaN(gy) ? "n/a" : $"{gy - stepsBottomY:+0.000;-0.000}m";
                Log($"  {name,-24} world=({wp.x,7:F2}, {wp.z,6:F2}) groundY={(float.IsNaN(gy) ? "none" : gy.ToString("F3"))} (vs G={stepsBottomY:F3}: {delta}) hit='{hName}'");
            }

            // Check campaign anchors relative to new building
            Log("=== CAMPAIGN ANCHORS VS NEW BUILDING ===");
            void LogAnc(string name, Vector3 w)
            {
                Vector3 loc = Quaternion.Inverse(fitRot) * (w - origin);
                Log($"  {name,-14} world=({w.x,7:F2}, {w.y,5:F2}, {w.z,6:F2}) -> local=({loc.x,6:F2}, {loc.y,6:F2}, {loc.z,6:F2})");
            }
            LogAnc("CityHallFront", CityHallFront);
            LogAnc("CityDoor", CityDoor);
            LogAnc("MayorAtDoor", MayorAtDoor);
            LogAnc("ScaffoldFoot", ScaffoldFoot);
            for (int i = 0; i < CampaignCameras.Length; i++) LogAnc($"Camera0{i + 1}", CampaignCameras[i]);

            // Save & hide old City Hall shell
            bool savedShellEn = shellRenderer.enabled;
            bool savedColEn = shellCollider && shellCollider.enabled;
            bool savedDetEn = building.details && building.details.enabled;
            bool savedIntRooms = building.interior && building.interior.rooms && building.interior.rooms.enabled;
            bool savedIntFurn = building.interior && building.interior.furniture && building.interior.furniture.enabled;

            var floors = new FloorData[4];
            for (int i = 0; i < 4; i++)
                floors[i] = JsonUtility.FromJson<FloorData>(File.ReadAllText(Path.Combine(resDir, $"floor{i}.json")));

            var tempMats = new List<Material>();
            var tempTexs = new List<Texture2D>();
            var tempMeshes = new List<Mesh>();
            var tempLights = new List<Light>();
            GameObject newHall = null, markers = null;
            Camera cam = null;
            RenderTexture rt = null;
            Texture2D tex = null;

            try
            {
                shellRenderer.enabled = false;
                if (shellCollider) shellCollider.enabled = false;
                if (building.details) building.details.enabled = false;
                if (building.interior)
                {
                    if (building.interior.rooms) building.interior.rooms.enabled = false;
                    if (building.interior.furniture) building.interior.furniture.enabled = false;
                }

                var matCache = LoadRealMaterials(texDir, tempMats, tempTexs);
                newHall = BuildRealHall(floors, origin, fitRot, matCache, tempMeshes, tempLights);
                markers = BuildMarkers(tempMats);
                markers.SetActive(false);

                const int W = 1280, H = 720;
                cam = new GameObject("ReplacePreviewCam").AddComponent<Camera>();
                cam.enabled = false;
                cam.nearClipPlane = 0.15f;
                cam.farClipPlane = 1400f;
                cam.clearFlags = CameraClearFlags.Skybox;
                rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                Vector3 center = origin + fitRot * new Vector3(29.9f, 5.6f, 13.4f);

                void SetLightsNear(Vector3 eye, float reach, bool on)
                {
                    float r2 = reach * reach;
                    foreach (var l in tempLights)
                    {
                        if (!l) continue;
                        bool enable = on && (l.transform.position - eye).sqrMagnitude < r2 && Mathf.Abs(l.transform.position.y - eye.y) < 4.5f;
                        l.enabled = enable;
                    }
                }

                void Shot(string file, Vector3 pos, Vector3 target, float fov, bool showMarkers = false, bool interiorLights = false)
                {
                    markers.SetActive(showMarkers);
                    SetLightsNear(pos, 26f, interiorLights);
                    cam.fieldOfView = fov;
                    cam.transform.position = pos;
                    cam.transform.LookAt(target, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
                }

                Shot("01_front_ne_1st_st.png",
                    center + fwdOut * 44f + rightNW * 42f + Vector3.up * 11f,
                    center + Vector3.down * 0.5f, 42f);

                Shot("02_front_se_angle.png",
                    center + fwdOut * 44f + leftSE * 42f + Vector3.up * 11f,
                    center + Vector3.down * 0.5f, 42f);

                Shot("03_rear_river_sw.png",
                    center + fwdIn * 44f + leftSE * 40f + Vector3.up * 12f,
                    center + Vector3.down * 0.5f, 42f);

                Shot("04_front_steps_door.png",
                    origin + fitRot * new Vector3(36.0f, 0.85f, -12.0f),
                    origin + fitRot * new Vector3(29.8f, 1.3f, 0.8f), 45f);

                Shot("05_campaign_markers_front.png",
                    center + fwdOut * 44f + rightNW * 42f + Vector3.up * 14f,
                    center + Vector3.up * 0.5f, 42f, showMarkers: true);

                Shot("06_top_island_fit.png",
                    center + fwdOut * 28f + rightNW * 62f + Vector3.up * 68f,
                    center, 45f);

                Shot("07_interior_lobby_view.png",
                    origin + fitRot * new Vector3(29.97f, 1.75f, 5.2f),
                    origin + fitRot * new Vector3(29.97f, 1.55f, -12.0f), 62f, interiorLights: true);

                Shot("08_interior_chambers_view.png",
                    origin + fitRot * new Vector3(22.5f, 10.1f, 15.0f),
                    origin + fitRot * new Vector3(36.5f, 9.6f, 15.0f), 62f, interiorLights: true);
            }
            finally
            {
                RenderTexture.active = null;
                if (cam) { cam.targetTexture = null; Object.DestroyImmediate(cam.gameObject); }
                if (rt) RenderTexture.ReleaseTemporary(rt);
                if (tex) Object.DestroyImmediate(tex);
                shellRenderer.enabled = savedShellEn;
                if (shellCollider) shellCollider.enabled = savedColEn;
                if (building.details) building.details.enabled = savedDetEn;
                if (building.interior)
                {
                    if (building.interior.rooms) building.interior.rooms.enabled = savedIntRooms;
                    if (building.interior.furniture) building.interior.furniture.enabled = savedIntFurn;
                }
                if (newHall) Object.DestroyImmediate(newHall);
                if (markers) Object.DestroyImmediate(markers);
                foreach (var m in tempMats) if (m) Object.DestroyImmediate(m);
                foreach (var t in tempTexs) if (t) Object.DestroyImmediate(t);
                foreach (var mesh in tempMeshes) if (mesh) Object.DestroyImmediate(mesh);
            }

            File.WriteAllText(reportPath, sb.ToString());
            Log($"Saved report -> {reportPath}");
            Log($"Saved 8 PNGs -> {outDir}");
        }

        public static void VerifyInstalled()
        {
            try
            {
                ExecuteVerifyInstalled();
                Debug.Log("[CityHallVerify] PASS");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static void ExecuteVerifyInstalled()
        {
            string workspaceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            string outDir = Path.Combine(workspaceRoot, ".work", "harness", "cityhall-installed");
            Directory.CreateDirectory(outDir);

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var shell = Object.FindObjectsByType<BreakableBuilding>()
                .FirstOrDefault(b => b.name == "Cedar Rapids City Hall");
            if (!shell) throw new Exception("Missing 'Cedar Rapids City Hall'");

            var hall = CityHallBuilding.InstallForTest();
            if (!hall) throw new Exception("CityHallBuilding.InstallForTest returned null");

            // Check shell disabled
            if (shell.GetComponent<MeshRenderer>().enabled) throw new Exception("Old shell MeshRenderer still enabled");
            if (shell.GetComponent<MeshCollider>().enabled) throw new Exception("Old shell MeshCollider still enabled");
            if (shell.details && shell.details.enabled) throw new Exception("Old shell details still enabled");
            if (hall.missingMaterials.Count > 0)
                throw new Exception("Missing City Hall materials: " + string.Join(", ", hall.missingMaterials));
            if (hall.basementBlockers.Count < 2)
                throw new Exception($"Expected 2 basement blockers, got {hall.basementBlockers.Count}");

            // Check proximity unload at 200m
            hall.UpdateProximityForEye(hall.BuildingCenterWorld + new Vector3(200f, 10f, 0f));
            if (hall.furnitureRoots.Any(g => g.activeSelf))
                throw new Exception("Furniture should be inactive at 200m");

            // Load floors 1..3 for verification
            Vector3 f1Eye = hall.transform.TransformPoint(new Vector3(29.97f, 1.75f, 5.2f));
            Vector3 f2Eye = hall.transform.TransformPoint(new Vector3(41.0f, 6.2f, 17.0f));
            Vector3 f3Eye = hall.transform.TransformPoint(new Vector3(22.5f, 10.1f, 15.0f));
            hall.UpdateProximityForEye(f1Eye);
            hall.UpdateProximityForEye(f2Eye);
            hall.UpdateProximityForEye(f3Eye);

            int lodCount = hall.GetComponentsInChildren<LODGroup>(true).Length;
            Debug.Log($"[CityHallVerify] Loaded furniture floors={hall.LoadedFurnitureFloorCount}, LODGroups(aeron/guest)={lodCount}, murals={string.Join(",", hall.loadedMurals)}, doors={hall.doors.Count}, roofY={hall.RoofWorldY:F2}");
            if (hall.LoadedFurnitureFloorCount != 3)
                throw new Exception($"Expected 3 furnished floors (1..3), got {hall.LoadedFurnitureFloorCount}");
            if (lodCount == 0)
                throw new Exception("Expected LODGroup proxies on aeron/guest chairs");
            if (hall.furnitureRoots[0].activeSelf)
                throw new Exception("Basement furniture should stay inactive");

            // Check unload again after loading
            hall.UpdateProximityForEye(hall.BuildingCenterWorld + new Vector3(200f, 10f, 0f));
            if (hall.furnitureRoots.Any(g => g.activeSelf))
                throw new Exception("Furniture failed to hide at 200m after loading");

            // Render 6 QA shots
            const int W = 1280, H = 720;
            var cam = new GameObject("VerifyCam").AddComponent<Camera>();
            cam.enabled = false;
            cam.nearClipPlane = 0.15f;
            cam.farClipPlane = 1400f;
            cam.clearFlags = CameraClearFlags.Skybox;
            var rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            var tempMats = new List<Material>();
            GameObject markers = null;

            try
            {
                // Build markers using UPDATED campaign coordinates
                markers = new GameObject("UpdatedCampaignMarkers");
                var unlit = Shader.Find("Unlit/Color");
                void Dot(string n, Vector3 p, Color c, float r)
                {
                    var m = new Material(unlit) { color = c };
                    tempMats.Add(m);
                    var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Object.DestroyImmediate(s.GetComponent<Collider>());
                    s.name = n;
                    s.transform.SetParent(markers.transform, false);
                    s.transform.position = p;
                    s.transform.localScale = Vector3.one * (r * 2f);
                    s.GetComponent<Renderer>().sharedMaterial = m;
                }
                Dot("CityDoor", new Vector3(-129.72f, 1.56f, 55.20f) + Vector3.up * 0.9f, Color.white, 0.45f);
                Dot("MayorAtDoor", new Vector3(-128.82f, 1.56f, 55.89f) + Vector3.up * 0.9f, new Color(0.2f, 0.55f, 1f), 0.45f);
                Dot("ScaffoldFoot", ScaffoldFoot, Color.green, 0.55f);
                Dot("Cam01", new Vector3(-126.65f, 2.06f, 53.34f), Color.yellow, 0.4f);
                Dot("Cam02", new Vector3(-133.76f, 4.76f, 62.62f), Color.yellow, 0.4f);
                Dot("Cam03", new Vector3(-131.75f, 9.9f, 60f), Color.yellow, 0.4f);
                Dot("Cam04", new Vector3(-132.15f, 16.34f, 59.7f), Color.yellow, 0.45f);
                Dot("Cam05", new Vector3(-150.25f, 16.34f, 39.36f), Color.yellow, 0.45f);

                var rot = hall.transform.rotation;
                Vector3 fwdOut = -(rot * Vector3.forward);
                Vector3 rightNW = rot * Vector3.right;
                Vector3 center = hall.BuildingCenterWorld;

                void Shot(string file, Vector3 pos, Vector3 target, float fov, bool showMarkers, bool doorHeld = false)
                {
                    markers.SetActive(showMarkers);
                    hall.HoldCampaignDoor(doorHeld);
                    hall.UpdateProximityForEye(pos, forceImmediateDoors: true);
                    cam.fieldOfView = fov;
                    cam.transform.position = pos;
                    cam.transform.LookAt(target, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
                }

                // 1: Outside 1st St SE with UPDATED campaign markers
                Shot("01_updated_campaign_markers.png",
                    center + fwdOut * 44f + rightNW * 42f + Vector3.up * 13f,
                    center + Vector3.up * 0.5f, 42f, showMarkers: true);

                // 2: Front steps & triple bronze entrance with campaign door held open
                Shot("02_front_door_held_open.png",
                    hall.transform.TransformPoint(new Vector3(33.5f, 1.3f, -8.5f)),
                    hall.transform.TransformPoint(new Vector3(29.8f, 1.2f, 0.6f)), 48f, showMarkers: true, doorHeld: true);

                // 3: Furnished 1st-floor Lobby & reception
                Shot("03_f1_lobby_furnished.png",
                    hall.transform.TransformPoint(new Vector3(29.97f, 1.75f, 4.8f)),
                    hall.transform.TransformPoint(new Vector3(29.97f, 1.55f, -6.0f)), 62f, showMarkers: false, doorHeld: true);

                // 4: Furnished 2nd-floor open office (Aeron chairs)
                Shot("04_f2_open_office_aerons.png",
                    hall.transform.TransformPoint(new Vector3(44.5f, 6.2f, 19.5f)),
                    hall.transform.TransformPoint(new Vector3(38.0f, 5.4f, 14.5f)), 62f, showMarkers: false);

                // 5: Furnished 3rd-floor Council Chambers (pews, dais, local murals)
                Shot("05_f3_council_chambers.png",
                    hall.transform.TransformPoint(new Vector3(22.5f, 10.1f, 15.0f)),
                    hall.transform.TransformPoint(new Vector3(36.5f, 9.6f, 15.0f)), 62f, showMarkers: false);

                // 6: 1st-floor stairwell looking at ascending flight vs basement blocker area
                Shot("06_f1_stairwell.png",
                    hall.transform.TransformPoint(new Vector3(6.2f, 1.7f, 11.6f)),
                    hall.transform.TransformPoint(new Vector3(10.0f, 1.6f, 12.2f)), 64f, showMarkers: false);
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(cam.gameObject);
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tex);
                if (markers) Object.DestroyImmediate(markers);
                foreach (var m in tempMats) if (m) Object.DestroyImmediate(m);
            }
        }

        static Dictionary<string, Material> LoadRealMaterials(string texDir, List<Material> tempMats, List<Texture2D> tempTexs)
        {
            var dict = new Dictionary<string, Material>();
            var std = Shader.Find("Standard");
            var ci = CultureInfo.InvariantCulture;

            Material Make(string name, Color col, float gloss, float metal, Texture2D tex, float size)
            {
                var m = new Material(std) { name = name, color = col };
                m.SetFloat("_Glossiness", gloss);
                m.SetFloat("_Metallic", metal);
                if (tex)
                {
                    m.mainTexture = tex;
                    m.mainTextureScale = Vector2.one / size;
                }
                tempMats.Add(m);
                dict[name] = m;
                return m;
            }

            string coloursFile = Path.Combine(texDir, "colours.txt");
            if (File.Exists(coloursFile))
            {
                foreach (var line in File.ReadAllLines(coloursFile))
                {
                    var a = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (a.Length > 5)
                        Make(a[0], new Color(float.Parse(a[1], ci), float.Parse(a[2], ci), float.Parse(a[3], ci)), float.Parse(a[4], ci), float.Parse(a[5], ci), null, 1f);
                }
            }

            foreach (var listName in new[] { "mats.txt", "mats_furniture.txt" })
            {
                string listFile = Path.Combine(texDir, listName);
                if (!File.Exists(listFile)) continue;
                foreach (var line in File.ReadAllLines(listFile))
                {
                    var a = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (a.Length < 5 || a[0] == "grass") continue;
                    string png = Path.Combine(texDir, a[0] + ".png");
                    Texture2D tex = null;
                    if (File.Exists(png))
                    {
                        tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                        tex.LoadImage(File.ReadAllBytes(png), false);
                        tex.wrapMode = TextureWrapMode.Repeat;
                        tex.anisoLevel = 8;
                        tex.Apply(true, true);
                        tempTexs.Add(tex);
                    }
                    Make(a[0], Color.white, float.Parse(a[2], ci), float.Parse(a[3], ci), tex, float.Parse(a[1], ci));
                }
            }

            var lamp = Make("lamp", Color.white, 0f, 0f, null, 1f);
            lamp.EnableKeyword("_EMISSION");
            lamp.SetColor("_EmissionColor", new Color(1.1f, 1.05f, 0.95f));

            var glass = Make("glass", new Color(0.75f, 0.88f, 0.9f, 0.22f), 0.92f, 0f, null, 1f);
            glass.SetOverrideTag("RenderType", "Transparent");
            glass.SetFloat("_Mode", 3f);
            glass.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
            glass.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            glass.SetInt("_ZWrite", 0);
            glass.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            glass.renderQueue = 3000;

            return dict;
        }

        static GameObject BuildRealHall(FloorData[] floors, Vector3 origin, Quaternion rot, Dictionary<string, Material> mats, List<Mesh> meshes, List<Light> lights)
        {
            var root = new GameObject("CityHallNewPreview");
            root.transform.SetPositionAndRotation(origin, rot);
            Material Mat(string n) => mats.TryGetValue(n, out var m) ? m : mats["cream"];

            GameObject Block(Transform p, Vector3 at, Vector3 along, Vector3 size, string mat)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(g.GetComponent<Collider>());
                g.transform.SetParent(p, false);
                g.transform.localPosition = at;
                g.transform.localRotation = Quaternion.LookRotation(along);
                g.transform.localScale = size;
                g.GetComponent<Renderer>().sharedMaterial = Mat(mat);
                return g;
            }

            foreach (var f in floors)
            {
                var fg = new GameObject($"Floor{f.floor}").transform;
                fg.SetParent(root.transform, false);

                if (f.parts != null)
                {
                    foreach (var p in f.parts)
                    {
                        string matName = p.mat.TrimEnd('!');
                        if (matName == "grass" || p.v == null || p.v.Length < 9) continue;
                        int n = p.v.Length / 3;
                        var v = new Vector3[n];
                        var uv = new Vector2[n];
                        var nr = new Vector3[n];
                        var tg = new Vector4[n];
                        var t = new int[n];
                        for (int i = 0; i < n; i++)
                        {
                            v[i] = new Vector3(p.v[i * 3], p.v[i * 3 + 1], p.v[i * 3 + 2]);
                            t[i] = i;
                        }
                        for (int i = 0; i < n; i += 3)
                        {
                            var k = Vector3.Cross(v[i + 1] - v[i], v[i + 2] - v[i]).normalized;
                            Vector3 side = Vector3.right, up = Vector3.forward;
                            if (Mathf.Abs(k.y) < 0.7f)
                            {
                                side = Vector3.Cross(k, Vector3.up).normalized;
                                up = Vector3.up;
                            }
                            for (int j = i; j < i + 3; j++)
                            {
                                nr[j] = k;
                                uv[j] = new Vector2(Vector3.Dot(v[j], side), Vector3.Dot(v[j], up));
                                tg[j] = new Vector4(side.x, side.y, side.z, Vector3.Dot(Vector3.Cross(k, side), up) < 0 ? -1 : 1);
                            }
                        }
                        var m = new Mesh { name = $"F{f.floor}_{matName}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                        m.vertices = v; m.normals = nr; m.tangents = tg; m.uv = uv; m.triangles = t;
                        m.RecalculateBounds();
                        meshes.Add(m);
                        var g = new GameObject(matName);
                        g.transform.SetParent(fg, false);
                        g.AddComponent<MeshFilter>().sharedMesh = m;
                        var r = g.AddComponent<MeshRenderer>();
                        r.sharedMaterial = Mat(matName);
                        r.shadowCastingMode = matName == "glass"
                            ? UnityEngine.Rendering.ShadowCastingMode.Off
                            : UnityEngine.Rendering.ShadowCastingMode.TwoSided;
                    }
                }

                if (f.doors != null)
                {
                    foreach (var d in f.doors)
                    {
                        Vector3 h = new(d.hx, d.y, d.hz), c = new(d.cx, d.y, d.cz);
                        var dp = new GameObject("Door").transform;
                        dp.SetParent(fg, false);
                        dp.localPosition = h;
                        dp.localRotation = Quaternion.LookRotation(c - h);
                        bool gate = d.style == "gate";
                        float W = d.width - 0.02f, H = gate ? 0.86f : f.doorHeight - 0.03f, mid = d.width / 2f;
                        void B(float y, float z, float hh, float ww, string mat, float th = 0.045f)
                            => Block(dp, new Vector3(0f, y, z), Vector3.forward, new Vector3(th, hh, ww), mat);
                        string wood = d.style == "entrance" ? "bronze" : "mahogany";
                        if (gate) { B(H / 2f + 0.05f, mid, H - 0.1f, W, "pew", 0.04f); B(H / 2f + 0.05f, mid, H - 0.34f, W - 0.2f, "walnut", 0.055f); }
                        else if (d.style == "solid" || W < 0.6f) B(H / 2f, mid, H, W, "door");
                        else
                        {
                            float s = 0.12f; B(H / 2f, 0.01f + s / 2f, H, s, wood); B(H / 2f, d.width - 0.01f - s / 2f, H, s, wood);
                            float w = W - 2f * s;
                            B(H - 0.07f, mid, 0.14f, w, wood); B(0.92f, mid, 0.15f, w, wood); B(0.14f, mid, 0.28f, w, wood);
                            B((H - 0.14f + 0.995f) / 2f, mid, H - 0.14f - 0.995f, w, "glass", 0.01f);
                            B((0.845f + 0.28f) / 2f, mid, 0.565f, w, "glass", 0.01f);
                        }
                    }
                }

                if (f.rails != null)
                {
                    foreach (var rl in f.rails)
                    {
                        if (rl.p == null || rl.p.Length < 6) continue;
                        Vector3 a = new(rl.p[0], rl.p[1] + 0.92f, rl.p[2]);
                        Vector3 b = new(rl.p[3], rl.p[4] + 0.92f, rl.p[5]);
                        var g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        Object.DestroyImmediate(g.GetComponent<Collider>());
                        g.transform.SetParent(fg, false);
                        g.transform.localPosition = (a + b) / 2f;
                        g.transform.localRotation = Quaternion.FromToRotation(Vector3.up, b - a);
                        g.transform.localScale = new Vector3(0.045f, (b - a).magnitude / 2f, 0.045f);
                        g.GetComponent<Renderer>().sharedMaterial = Mat("rail");
                    }
                }

                if (f.lights != null)
                {
                    foreach (var s in f.lights)
                    {
                        var l = new GameObject("Light").AddComponent<Light>();
                        l.transform.SetParent(fg, false);
                        l.transform.localPosition = new Vector3(s.x, s.y - 0.55f, s.z);
                        l.type = LightType.Point;
                        l.range = s.kind == "chamber" ? 12f : 9f;
                        l.intensity = s.kind == "service" ? 0.9f : 1.3f;
                        l.color = new Color(1f, 0.95f, 0.87f);
                        l.shadows = LightShadows.None;
                        l.enabled = false;
                        lights.Add(l);
                    }
                }
            }
            return root;
        }

        static GameObject BuildOverlay(string name, FloorData[] floors, Vector3 origin, Quaternion rot, List<Material> mats, List<Mesh> meshes)
        {
            var root = new GameObject(name);
            root.transform.SetPositionAndRotation(origin, rot);
            var unlit = Shader.Find("Unlit/Color");
            var glassMat = new Material(unlit) { color = GlassColor };
            mats.Add(glassMat);

            foreach (var f in floors)
            {
                var wallMat = new Material(unlit) { color = FloorColors[Mathf.Clamp(f.floor, 0, 3)] };
                mats.Add(wallMat);
                var fg = new GameObject($"F{f.floor}");
                fg.transform.SetParent(root.transform, false);
                foreach (var p in f.parts)
                {
                    if (!OverlayMats.Contains(p.mat) || p.v == null || p.v.Length < 9) continue;
                    int n = p.v.Length / 3;
                    var verts = new Vector3[n];
                    var tris = new int[n];
                    for (int i = 0; i < n; i++)
                    {
                        verts[i] = new Vector3(p.v[i * 3], p.v[i * 3 + 1], p.v[i * 3 + 2]);
                        tris[i] = i;
                    }
                    var mesh = new Mesh { name = $"F{f.floor}_{p.mat}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                    mesh.vertices = verts;
                    mesh.triangles = tris;
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    meshes.Add(mesh);
                    var go = new GameObject(p.mat);
                    go.transform.SetParent(fg.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterial = p.mat == "glass" ? glassMat : wallMat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
            }
            return root;
        }

        static GameObject BuildMarkers(List<Material> mats)
        {
            var root = new GameObject("FitMarkers");
            var unlit = Shader.Find("Unlit/Color");
            void Dot(string n, Vector3 p, Color c, float r)
            {
                var m = new Material(unlit) { color = c };
                mats.Add(m);
                var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.DestroyImmediate(s.GetComponent<Collider>());
                s.name = n;
                s.transform.SetParent(root.transform, false);
                s.transform.position = p;
                s.transform.localScale = Vector3.one * (r * 2f);
                s.GetComponent<Renderer>().sharedMaterial = m;
            }
            Dot("CityDoor", CityDoor + Vector3.up * 0.9f, Color.white, 0.55f);
            Dot("MayorAtDoor", MayorAtDoor + Vector3.up * 0.9f, new Color(0.2f, 0.55f, 1f), 0.55f);
            Dot("ScaffoldFoot", ScaffoldFoot, Color.green, 0.65f);
            for (int i = 0; i < CampaignCameras.Length; i++)
                Dot($"Camera0{i + 1}", CampaignCameras[i], new Color(1f, 0.9f, 0.1f), 0.45f);
            return root;
        }

        static Material MakeGhost(Material src, float alpha, List<Material> pool)
        {
            var m = new Material(Shader.Find("Standard"));
            m.SetFloat("_Mode", 3f);
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = 3000;
            Color c = src && src.HasProperty("_Color") ? src.color : new Color(0.8f, 0.78f, 0.74f);
            c.a = alpha;
            m.color = c;
            if (src && src.HasProperty("_MainTex") && src.mainTexture)
            {
                m.mainTexture = src.mainTexture;
                m.mainTextureScale = src.mainTextureScale;
                m.mainTextureOffset = src.mainTextureOffset;
            }
            pool.Add(m);
            return m;
        }

        static bool IsBuildingCollider(Collider c, BreakableBuilding b)
        {
            if (c.transform.IsChildOf(b.transform)) return true;
            if (b.details && c.transform.IsChildOf(b.details.transform)) return true;
            if (b.interior && c.transform.IsChildOf(b.interior.transform)) return true;
            return false;
        }

        static Vector2 Fwd(float yawDeg)
        {
            float r = yawDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(r), Mathf.Cos(r));
        }

        static float MinY(float[] v) { float m = float.MaxValue; for (int i = 1; i < v.Length; i += 3) if (v[i] < m) m = v[i]; return m; }
        static float MaxY(float[] v) { float m = float.MinValue; for (int i = 1; i < v.Length; i += 3) if (v[i] > m) m = v[i]; return m; }
        static string RangeY(float[] v) => $"[{MinY(v):F3}, {MaxY(v):F3}]";
        static string RangeXYZ(float[] v)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int i = 0; i < v.Length; i += 3)
            {
                if (v[i] < x0) x0 = v[i]; if (v[i] > x1) x1 = v[i];
                if (v[i + 1] < y0) y0 = v[i + 1]; if (v[i + 1] > y1) y1 = v[i + 1];
                if (v[i + 2] < z0) z0 = v[i + 2]; if (v[i + 2] > z1) z1 = v[i + 2];
            }
            return $"X=[{x0:F3},{x1:F3}] ({x1 - x0:F3}m) Y=[{y0:F3},{y1:F3}] Z=[{z0:F3},{z1:F3}] ({z1 - z0:F3}m)";
        }

        static List<string> SummarizeCourts(List<(float uRel, float maxVRel)> bins, float fullD)
        {
            var res = new List<string>();
            float thresh = fullD - 3.0f;
            int start = -1;
            for (int i = 0; i <= bins.Count; i++)
            {
                bool recessed = i < bins.Count && bins[i].maxVRel < thresh;
                if (recessed && start < 0) start = i;
                else if (!recessed && start >= 0)
                {
                    if (i - start >= 2)
                    {
                        float u0 = bins[start].uRel - 0.5f;
                        float u1 = bins[i - 1].uRel + 0.5f;
                        float vMinRec = bins.Skip(start).Take(i - start).Min(b => b.maxVRel);
                        res.Add($"u=[{u0:F1}..{u1:F1}]m (w={u1 - u0:F1}m) recessed to v={vMinRec:F2}m (depth={fullD - vMinRec:F2}m)");
                    }
                    start = -1;
                }
            }
            if (res.Count == 0) res.Add($"none detected (thresh={thresh:F2}m)");
            return res;
        }

        static string FormatHistogramY(string label, Vector3[] pts, float yMin, float yMax)
        {
            int bins = Mathf.Max(1, Mathf.CeilToInt((yMax - yMin) * 2f));
            var counts = new int[bins];
            foreach (var p in pts)
            {
                int idx = Mathf.FloorToInt((p.y - yMin) * 2f);
                if (idx >= 0 && idx < bins) counts[idx]++;
            }
            var sb = new StringBuilder();
            for (int i = 0; i < bins; i++)
                if (counts[i] > 0) sb.Append($"{yMin + i * 0.5f:F1}:{counts[i]} ");
            return $"Y-hist {label}: {sb}";
        }
    }
}
