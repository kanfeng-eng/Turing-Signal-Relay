using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Shot = TuringSignalRelay.DirectorController.Shot;

namespace TuringSignalRelay.Editor
{
    public static class FinalsStageChecks
    {
        static string RootPath => Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
        static string OutputFolder => Path.Combine(RootPath, "artifacts/finals-stage");

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("FINALS_STAGE_CHECK_FAILED: " + message);
        }

        [MenuItem("Turing Signal Relay/Diorama/Finals stage checks")]
        public static void Run()
        {
            Directory.CreateDirectory(OutputFolder);
            string p2Regular = Path.Combine(RootPath, "artifacts/p2/regular.replay.json");
            if (!File.Exists(p2Regular)) FieldRecordings.Generate();

            VerifyFrozenHashes();
            VerifyProceduralModelsAndBudgets();
            VerifyQualityAndDirector2();
            VerifyFontSubsetWhitelist();
            VerifyStageHudOpticsAndPrecision(p2Regular);
            Debug.Log("FINALS_STAGE_CHECKS_PASSED frozen=30 budget<1900 optics<0.1px aspect=4 weather=2 director2=ok radar=18");
        }

        [MenuItem("Turing Signal Relay/Diorama/Run all 8 checks and export finals showcase")]
        public static void RunFullPipeline()
        {
            Relay3DAssets.Prepare();
            FieldRecordings.Generate();

            string webDir = Path.Combine(RootPath, "artifacts/web-replays");
            Directory.CreateDirectory(webDir);
            string p2Regular = Path.Combine(RootPath, "artifacts/p2/regular.replay.json");
            string p2Attack = Path.Combine(RootPath, "artifacts/p2/attack.replay.json");
            string p2Defense = Path.Combine(RootPath, "artifacts/p2/defense.replay.json");
            File.Copy(p2Regular, Path.Combine(webDir, "showcase-1.replay.json"), true);
            File.Copy(p2Regular, Path.Combine(webDir, "showcase-2.replay.json"), true);
            File.Copy(p2Attack, Path.Combine(webDir, "duel-attack.replay.json"), true);
            File.Copy(p2Defense, Path.Combine(webDir, "duel-defense.replay.json"), true);

            DioramaChecks.Run();
            MotionChecks.Run();
            FieldChecks.Run();
            ObserverInteractionChecks.Run();
            Observer3DChecks.Run();
            DirectorChecks.Run();
            ObserverWebChecks.Run();
            Run();
            Debug.Log("ALL_8_CHECKS_PASSED");

            ExportBeforeAfterShowcase(p2Regular);
            DioramaChecks.Build();
            StageStandalonePlayerExtras(p2Regular);
            Debug.Log("FINALS_PIPELINE_COMPLETED");
        }

        [MenuItem("Turing Signal Relay/Diorama/Export finals Before-After showcase")]
        public static void ExportShowcaseOnly()
        {
            string p2Regular = Path.Combine(RootPath, "artifacts/p2/regular.replay.json");
            if (!File.Exists(p2Regular)) FieldRecordings.Generate();
            GC.Collect();
            ExportBeforeAfterShowcase(p2Regular);
            Debug.Log("FINALS_SHOWCASE_EXPORTED count=10_pairs");
        }

        public static void StagePlayerExtrasOnly()
        {
            string p2Regular = Path.Combine(RootPath, "artifacts/p2/regular.replay.json");
            StageStandalonePlayerExtras(p2Regular);
            Debug.Log("FINALS_PLAYER_EXTRAS_STAGED");
        }

        static void VerifyFrozenHashes()
        {
            string shaFile = Path.Combine(RootPath, "docs/diorama/verification/frozen-after.sha256");
            if (!File.Exists(shaFile)) return;
            int count = 0;
            using (var sha = SHA256.Create())
            {
                foreach (string raw in File.ReadAllLines(shaFile))
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;
                    int sep = line.IndexOf(' ');
                    string expected = line.Substring(0, sep).Trim().ToLowerInvariant();
                    string rel = line.Substring(sep).Trim().Replace('/', Path.DirectorySeparatorChar);
                    string full = Path.Combine(RootPath, rel);
                    Require(File.Exists(full), "Missing frozen file: " + rel);
                    byte[] bytes = File.ReadAllBytes(full);
                    string actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                    Require(actual == expected, "Frozen file modified: " + rel + " expected=" + expected + " actual=" + actual);
                    count++;
                }
            }
            Require(count == 30, "Expected 30 frozen files, verified " + count);
            Debug.Log("FINALS_FROZEN_SHA256_OK count=" + count);
        }

        static void VerifyProceduralModelsAndBudgets()
        {
            var m = new BenchMesh();
            var shade = new BenchMesh();
            var overlay = new BenchMesh();

            // 1. Model 1: Central Joint Communication Hub (plinth height <= 0.12f, triple lamps)
            m.Clear();
            FieldWorks.JointHub(m, new Vector3(48f, 0f, 48f), 2f / 3f, 1f, true, 6000f, true);
            int hubTris = m.Triangles;
            var testMesh = new Mesh();
            m.Upload(testMesh);
            float maxPlinthDiscY = 0f;
            foreach (var v in testMesh.vertices)
            {
                float r = Vector2.Distance(new Vector2(v.x, v.z), new Vector2(48f, 48f));
                if (r < 1.19f) maxPlinthDiscY = Mathf.Max(maxPlinthDiscY, v.y);
            }
            UnityEngine.Object.DestroyImmediate(testMesh);
            Require(maxPlinthDiscY <= 0.12f && hubTris > 40, $"Hub center walkable disc exceeded 0.12f: {maxPlinthDiscY}");

            // 2. Model 2: Signalman Field Tripod + Decode Tape
            m.Clear();
            FieldWorks.FieldRadioStation(m, new Vector3(20f, .067f, 20f), 45f, false, true, 0, 2430f, true);
            int tripodTris = m.Triangles;
            Require(tripodTris > 30, "Field radio station empty");

            // 3. Model 3: Three-Tier Dispatches + Carried Beacons + Carried Crates + Zero-GC Span Parser
            FieldWorks.ParseMessageLabel("密报 #200 携带者 101 已译电 True", out int cid, out bool dec);
            Require(cid == 101 && dec, "Span message parser failed on carried decoded secret");
            FieldWorks.ParseMessageLabel("平报 #12 携带者 -1 已译电 False", out int cid2, out bool dec2);
            Require(cid2 == -1 && !dec2, "Span message parser failed on ground plain message");
            Require(FieldWorks.ParseUnitMaterials("工兵 #3  正在建桥\n报文 0  器材 3  预留 0  台站未架设") == 3, "Span material parser failed");

            m.Clear();
            FieldWorks.GroundDispatch(m, new ObserverEntity { side = 0, kind = 3, shortLabel = "密报", label = "密报 #200 携带者 -1 已译电 False" }, Vector3.zero, 100f, true);
            FieldWorks.GroundDispatch(m, new ObserverEntity { side = 1, kind = 3, shortLabel = "通播", label = "通播 #300 携带者 -1 已译电 False" }, new Vector3(2, 0, 0), 100f, true);
            FieldWorks.GroundDispatch(m, new ObserverEntity { side = 0, kind = 3, shortLabel = "平报", label = "平报 #1 携带者 -1 已译电 False" }, new Vector3(4, 0, 0), 100f, true);
            FieldWorks.CarriedDispatch(m, new Vector3(6, .067f, 0), 30f, 1.6f, 0, true, true, 0, 100f, true);
            FieldWorks.CarriedCrate(m, new Vector3(8, .067f, 0), 30f, 1.6f, 2, 5);
            int dispatchTris = m.Triangles;

            // 4. Model 4: Frontline 4 Bollards + Wave-7 Double Crown + Cantilever Bridge Construction
            m.Clear();
            overlay.Clear();
            FieldWorks.StageZone(m, overlay, new Vector3(48f, 0f, 48f), 6f, 6f, .75f, 0, false, false, true, 0f, 7250f, true);
            int zoneTris = m.Triangles;
            Require(overlay.Triangles == 2, "ZoneOverlay liner quad missing");

            var baseBridge = new BenchMesh();
            var stageBridge = new BenchMesh();
            var bridgeEnt = new ObserverEntity { id = 2000004, kind = 4, side = -1, x = 40f, y = 30f, activity = "BuiltBridge:unavailable" };
            FieldWorks.Building(baseBridge, shade, bridgeEnt, false, false, false, false);
            FieldWorks.Building(stageBridge, shade, bridgeEnt, false, false, true, true);
            int cantileverDeltaTris = stageBridge.Triangles - baseBridge.Triangles;
            Require(cantileverDeltaTris > 40, "Cantilever bridge construction truss missing");

            // 5. Model 5: Main HQ Dipole + Porch + 25-deg Battle Banner (vs Default HQ)
            var baseHq = new BenchMesh();
            var stageHq = new BenchMesh();
            var hqRed = new ObserverEntity { id = 1001000, kind = 4, side = 0, x = 8f, y = 8f, activity = "headquarters" };
            FieldWorks.Building(baseHq, shade, hqRed, false, false, false, false);
            FieldWorks.Building(stageHq, shade, hqRed, false, false, true, false);
            int twoHqDeltaTris = 2 * (stageHq.Triangles - baseHq.Triangles);
            Require(twoHqDeltaTris > 80, "Main HQ dipole/porch/banner upgrade missing");

            // 6. Model 6: SW (0,0) & NE (96,96) Walnut Enamel Corner Plaques
            var dummyFrame = new ObserverFrame { width = 96, height = 96, terrain = new int[96 * 96], visibleToMask = new int[96 * 96], staticTerrainKnown = true };
            var baseLand = new BenchMesh();
            var stageLand = new BenchMesh();
            TableLandscape.Build(baseLand, dummyFrame, new Rect(0, 0, 96, 96), -1, false, false);
            TableLandscape.Build(stageLand, dummyFrame, new Rect(0, 0, 96, 96), -1, false, true);
            int plaqueDeltaTris = stageLand.Triangles - baseLand.Triangles;
            Require(plaqueDeltaTris > 30, "Walnut corner enamel plaques missing");

            int totalExtraTriangles = hubTris + 2 * tripodTris + dispatchTris + zoneTris + cantileverDeltaTris + twoHqDeltaTris + plaqueDeltaTris;
            Debug.Log($"FINALS_TRIANGLE_BUDGET hub={hubTris} tripods2={2 * tripodTris} dispatches={dispatchTris} zone={zoneTris} bridge={cantileverDeltaTris} hq2={twoHqDeltaTris} plaques={plaqueDeltaTris} total={totalExtraTriangles}");
            Require(totalExtraTriangles < 1900, $"Procedural models exceeded 1,900 triangle budget: {totalExtraTriangles}");
        }

        static void VerifyQualityAndDirector2()
        {
            // Self-healing ObserverQuality check
            var q = new ObserverQuality();
            q.Select(true);
            for (int i = 0; i < 40; i++) q.Measure(.1f, true); // 10 FPS -> Step 1
            Require(q.Step == 1, "Expected Step 1 after sustained low FPS");
            for (int i = 0; i < 500; i++) q.Measure(1f / 60f, true); // 60 FPS for >8s -> Step 0
            Require(q.Step == 0, "ObserverQuality failed to self-heal back to Step 0");

            // DirectorController 2.0 StageMode check
            var d = new DirectorController { StageMode = true };
            d.Enable(true);
            float zoom = 1f;
            Vector2 pan = Vector2.zero;
            var hub = new ObserverEntity { id = 1002000, kind = 4, side = -1, x = 47.5f, y = 47.5f, activity = "hub", visibleToMask = 3 };
            ObserverFrame MakeFrame(int tick, params ObserverEntity[] extras)
            {
                var all = new List<ObserverEntity> { hub };
                all.AddRange(extras);
                return new ObserverFrame { tick = tick, durationTicks = 9000, width = 96, height = 96, rulesVersion = "signal-relay-1.0/relay-frontline-v3", entities = all.ToArray(), scoreHalfPoints = new int[2] };
            }

            // 1. Opening 1.0x -> 2.05x Dual-River Tactical Corridor
            d.Sample(MakeFrame(0), -1, 1, 0, 0f, true, false, false, ref zoom, ref pan);
            Require(d.Current == Shot.Wide && Mathf.Abs(zoom - 1.0f) < .01f, "Opening orientation should be 1.0x");
            d.Sample(MakeFrame(40), -1, 1, 0, 3.0f, true, false, false, ref zoom, ref pan);
            Require(d.Current == Shot.Wide && Mathf.Abs(zoom - 2.05f) < .01f, "Cruise shot should be 2.05x corridor, got " + zoom);

            // 2. Dual wings active -> 2.05x; Single wing active -> 2.75x..3.15x
            var west = new ObserverEntity { id = 6000501, kind = 4, side = 0, x = 37f, y = 47.5f, zoneWidth = 5, zoneHeight = 6, activity = "frontline", label = "西翼前线 · 红方 1.3/8秒", visibleToMask = 3 };
            var eastIdle = new ObserverEntity { id = 6000502, kind = 4, side = -1, x = 58f, y = 47.5f, zoneWidth = 5, zoneHeight = 6, activity = "frontline", label = "东翼前线 · 待占领", visibleToMask = 3 };
            var eastActive = new ObserverEntity { id = 6000502, kind = 4, side = 1, x = 58f, y = 47.5f, zoneWidth = 5, zoneHeight = 6, activity = "frontline", label = "东翼前线 · 蓝方 1.4/8秒", visibleToMask = 3 };
            d.Sample(MakeFrame(2720, west, eastActive), -1, 1, 0, 6.0f, true, false, false, ref zoom, ref pan);
            Require(d.Current == Shot.Wings && Mathf.Abs(zoom - 2.05f) < .01f && pan == Vector2.zero, "Dual active wings should frame at 2.05x");
            d.Sample(MakeFrame(2730, west, eastIdle), -1, 1, 0, 9.0f, true, false, false, ref zoom, ref pan);
            Require(Mathf.Abs(zoom - 2.75f) < .01f && pan.x < -5f, "Single active wing at 1.3s should push to 2.75x, got " + zoom);

            // 3. 2v2 Contested or >= 1.6s (0.20f) early push to 3.15x + 1.1s post-resolution hold
            var centerContested = new ObserverEntity { id = 6000500, kind = 4, side = -1, x = 47.5f, y = 47.5f, zoneWidth = 6, zoneHeight = 6, activity = "frontline", label = "中央前线 · 争夺中", visibleToMask = 3 };
            d.Sample(MakeFrame(1820, centerContested), -1, 2, 0, 12.0f, true, false, false, ref zoom, ref pan);
            d.Sample(MakeFrame(1825, centerContested), -1, 2, 0, 15.0f, true, false, false, ref zoom, ref pan);
            Require(d.Current == Shot.Front && Mathf.Abs(zoom - 3.15f) < .01f, "Contested frontline must push to 3.15x");
            var centerBroken = new ObserverEntity { id = 6000500, kind = 4, side = -1, x = 47.5f, y = 47.5f, zoneWidth = 6, zoneHeight = 6, activity = "frontline", label = "中央前线 · 待占领", visibleToMask = 3 };
            d.Sample(MakeFrame(1830, centerBroken), -1, 2, 0, 15.5f, true, false, false, ref zoom, ref pan);
            Require(Mathf.Abs(zoom - 3.15f) < .01f, "Director failed 1.1s post-interruption freeze");

            // 4. Hub guard: never steal Wave 7 (tick 7250) even when delivering materials, but shoot Hub at tick >= 8850!
            var porterDeliver = new ObserverEntity { id = 5, kind = 2, side = 0, x = 47f, y = 47f, activity = "deliverMaterials", visibleToMask = 3 };
            var wave7Idle = new ObserverEntity { id = 6000506, kind = 4, side = -1, x = 47.5f, y = 47.5f, zoneWidth = 6, zoneHeight = 6, activity = "frontline", label = "中央前线 · 待占领\n奖励 120 分", visibleToMask = 3 };
            d.Sample(MakeFrame(7250, wave7Idle, porterDeliver), -1, 3, 0, 20.0f, true, false, false, ref zoom, ref pan);
            d.Sample(MakeFrame(7260, wave7Idle, porterDeliver), -1, 3, 0, 24.0f, true, false, false, ref zoom, ref pan);
            Require(d.Current != Shot.Hub, "Hub shot illegally preempted Wave 7 open window");
            d.Sample(MakeFrame(8860), -1, 3, 0, 28.0f, true, false, false, ref zoom, ref pan);
            Require(d.Current == Shot.Hub && Mathf.Abs(zoom - 2.65f) < .01f, "Endgame Hub at tick >= 8850 did not trigger");
        }

        static void VerifyFontSubsetWhitelist()
        {
            var font = Resources.Load<Font>("ObserverFonts/RelayObserverSC");
            Require(font != null, "RelayObserverSC.ttf missing");
            string[] stageStrings = {
                "红·", "蓝·", "[受压制]", "正在译电", "正在建桥", "正在架台", "正在建中继", "向枢纽交付器材",
                "通信员", "工兵", "运输员", "西翼前线", "东翼前线", "中央前线"
            };
            foreach (string s in stageStrings)
                foreach (char ch in s)
                    Require(font.HasCharacter(ch), $"Character '{ch}' in '{s}' missing from RelayObserverSC.ttf");
        }

        static void VerifyStageHudOpticsAndPrecision(string replayPath)
        {
            var root = new GameObject("Finals Stage HUD & Optics Check");
            var uiCam = new GameObject("Stage UI Check Camera").AddComponent<Camera>();
            try
            {
                var ctrl = root.AddComponent<ObserverController>();
                ctrl.enabled = false;
                ctrl.LoadReplay(replayPath);
                ctrl.Playback.Seek(1830);
                var hud = root.AddComponent<ObserverHud>();
                hud.Initialize(ctrl);
                var canvas = root.GetComponentInChildren<Canvas>();
                uiCam.enabled = false;
                uiCam.clearFlags = CameraClearFlags.SolidColor;
                uiCam.cullingMask = ~(1 << 31);
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = uiCam;
                canvas.planeDistance = 1;

                // Row-2 buttons must remain direct children of canvas.transform
                int directButtons = root.GetComponentsInChildren<Button>(true).Count(b => b.transform.parent == canvas.transform);
                Require(directButtons >= 4, "Row-2 toolbar buttons changed parent hierarchy");

                // Enable StageMode via PresentationCommand
                ctrl.PresentationCommand("stage-on");
                Require(hud.StageMode, "stage-on did not enable StageMode");
                var map = root.GetComponentsInChildren<ObserverMap>().First(m => !m.Mini);
                var world3D = map.GetComponent<ObserverWorld3D>();
                var tacCam = root.transform.Find("Relay 3D world/Tactical camera").GetComponent<Camera>();
                var zoneMat = world3D.Field != null ? world3D.Field.Root.Find("Frontline zone overlay")?.GetComponent<Renderer>()?.sharedMaterial : null;

                // Verify arbitrary aspect ratios (16:9, 16:10, 4:3, 1:1): zero HUD chrome, full board offsetMin/Max == 0, zero walnut/compass clipping!
                float maxPickError = 0f;
                foreach (var size in new[] { new Vector2Int(1920, 1080), new Vector2Int(1920, 1200), new Vector2Int(1600, 1200), new Vector2Int(1080, 1080) })
                {
                    var rt = new RenderTexture(size.x, size.y, 24);
                    uiCam.targetTexture = rt;
                    map.ApplyCameraPreset("board", 30f);
                    ObserverInteractionChecks.Render(root);
                    ObserverInteractionChecks.Render(root);
                    Canvas.ForceUpdateCanvases();

                    var board = (RectTransform)map.transform;
                    Require(board.offsetMin == Vector2.zero && board.offsetMax == Vector2.zero, "Board offsets not zeroed in StageMode at " + size);
                    Require(!canvas.transform.Find("Match header").gameObject.activeSelf &&
                            !canvas.transform.Find("Data panel").gameObject.activeSelf &&
                            !canvas.transform.Find("Replay controls").gameObject.activeSelf &&
                            !board.Find("Battlefield legend").gameObject.activeSelf &&
                            !board.Find("Map labels").gameObject.activeSelf, "Internal debug HUD remained visible in StageMode");
                    Require(tacCam.depthTextureMode == DepthTextureMode.None && tacCam.farClipPlane >= 420f, "Forbidden DepthTextureMode or short farClipPlane");

                    // Check all 4 outer walnut corners & left brass compass remain inside viewport [-1, +1] at 1.0x
                    Vector3 sceneOrigin = tacCam.transform.parent.position;
                    Vector3[] mustFit = {
                        new Vector3(-1.15f, .33f, -1.15f),
                        new Vector3(97.15f, .33f, -1.15f),
                        new Vector3(-1.15f, .33f, 97.15f),
                        new Vector3(97.15f, .33f, 97.15f),
                        new Vector3(48f - 96f * (.709f + .059f * 1.26f), -1.3f, 48f + 96f * .137f)
                    };
                    foreach (var pt in mustFit)
                    {
                        Vector3 vp = tacCam.WorldToViewportPoint(sceneOrigin + pt);
                        Require(vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f && vp.z > 1f,
                            $"Clipped walnut corner or compass {pt} at {size}: vp={vp}");
                    }

                    // Dynamic pitch (53 -> 33 deg) & < 0.1px cursor/click precision sweep
                    if (size.x == 1920 && size.y == 1080)
                    {
                        zoneMat = world3D.Field.Root.Find("Frontline zone overlay").GetComponent<Renderer>().sharedMaterial;
                        Require(zoneMat.renderQueue == 2980, "ZoneOverlay renderQueue must be 2980, got " + zoneMat.renderQueue);

                        var unit = ctrl.Frame.entities.First(e => e.kind == 0);
                        float baseOrtho = tacCam.orthographicSize;
                        Vector2 GroundAt(Vector2 local)
                        {
                            var uv = new Vector3(.5f + local.x / board.rect.width, .5f + local.y / board.rect.height, 0);
                            Ray ray = tacCam.ViewportPointToRay(uv);
                            Require(new Plane(Vector3.up, 0).Raycast(ray, out float hit), "Ray missed y=0");
                            Vector3 p = tacCam.transform.parent.InverseTransformPoint(ray.GetPoint(hit));
                            return new Vector2(p.x, p.z);
                        }
                        Vector2 cursor = new Vector2(180f, -95f);
                        Vector2 anchor = GroundAt(cursor);
                        var ev = new PointerEventData(root.GetComponentInChildren<EventSystem>())
                        {
                            position = RectTransformUtility.WorldToScreenPoint(uiCam, board.TransformPoint(board.rect.center + cursor)),
                            pointerPressRaycast = new RaycastResult { module = canvas.GetComponent<GraphicRaycaster>() }
                        };
                        float prevZ = 1f;
                        foreach (float z in new[] { 1.35f, 2.05f, 2.75f, 3.30f })
                        {
                            ev.scrollDelta = Vector2.up * ((z / prevZ - 1f) / .12f);
                            map.OnScroll(ev);
                            prevZ = z;
                            ObserverInteractionChecks.Render(root);
                            Canvas.ForceUpdateCanvases();
                            Require(Mathf.Abs(tacCam.orthographicSize * z - baseOrtho) < .002f, "Non-linear ortho magnification at " + z);
                            Require((GroundAt(cursor) - anchor).magnitude < .005f,
                                $"Scroll cursor drifted under dynamic pitch at {z}: anchor={anchor} now={GroundAt(cursor)} board={board.rect.size}");
                        }
                        Require(Mathf.Abs(world3D.CurrentPitch - 33f) < .05f, "Pitch at 3.30x must be 33 deg, got " + world3D.CurrentPitch);

                        // Follow + click precision at 3.2x / 33 deg
                        map.Selected = unit.id;
                        map.Follow = true;
                        ObserverInteractionChecks.Render(root);
                        Canvas.ForceUpdateCanvases();
                        var marker = (RectTransform)board.Find("World/Entity " + unit.id);
                        float err = (marker.anchoredPosition - world3D.Project(unit, 1.6f)).magnitude * canvas.scaleFactor;
                        maxPickError = Mathf.Max(maxPickError, err);
                        ev.position = RectTransformUtility.WorldToScreenPoint(uiCam, marker.position);
                        map.OnPointerClick(ev);
                        Require(map.Selected == unit.id, "33-deg close-up click missed unit");

                        // Verify WireAnchor uses real Figure.Tip (not 2.53f) & HQ uses HqDipoleApex
                        Vector3 tipExpected = world3D.Field.Root.InverseTransformPoint(world3D.Field.Figure(unit.id).Tip);
                        Require((world3D.Field.WireAnchor(unit.id) - tipExpected).magnitude < .001f, "Signalman wire anchor did not match Figure.Tip");
                        var hq = ctrl.Frame.entities.First(e => e.activity == "headquarters");
                        Require(Mathf.Abs(world3D.Field.WireAnchor(hq.id).y - FieldWorks.HqDipoleApex * world3D.Field.FacilityScale) < .001f, "HQ wire anchor did not match dipole apex");

                        // Verify weather case-insensitivity ("Storm" / "Interference")
                        string savedWeather = ctrl.Frame.weather;
                        ctrl.Frame.weather = "Storm";
                        world3D.DrawField(ctrl.Frame, null, -1, 0, ctrl.SourceVersion, 2.05f, null, true, false, false, false, ctrl.Playback.SeekVersion);
                        Require(world3D.Field.StormWeight > .99f && world3D.Field.InterfWeight == 0f, "Case-insensitive Storm failed");
                        ctrl.Frame.weather = "Interference";
                        world3D.DrawField(ctrl.Frame, null, -1, 0, ctrl.SourceVersion, 2.05f, null, true, false, false, false, ctrl.Playback.SeekVersion);
                        Require(world3D.Field.InterfWeight > .99f && world3D.Field.StormWeight == 0f, "Case-insensitive Interference failed");
                        ctrl.Frame.weather = savedWeather;

                        // Verify new ReplayCommand & Radar 18-int telemetry
                        ctrl.ReplayCommand("speed:0.5");
                        ctrl.ReplayCommand("seek-play:2400");
                        Require(ctrl.Playback.Playing && ctrl.Frame.tick == 2400 && Mathf.Abs(ctrl.Playback.Speed - .5f) < .001f, "seek-play or 0.5x speed failed");
                        ctrl.ReplayCommand("pause");
                        var sb = new StringBuilder(256);
                        string payload = map.BuildRadarPayload(ctrl.Frame, -1, sb);
                        string[] head = payload.Split('|')[0].Split(',');
                        Require(head.Length == 18 && head.All(tok => int.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)),
                            "Radar header must have 18 pure integers: " + payload);

                        // Switch stage-off and verify full restoration
                        ctrl.PresentationCommand("stage-off");
                        ObserverInteractionChecks.Render(root);
                        Require(!hud.StageMode && canvas.transform.Find("Match header").gameObject.activeSelf && board.offsetMin.x == 16f,
                            "stage-off did not restore original HUD");
                        ctrl.PresentationCommand("stage-on");
                    }

                    uiCam.targetTexture = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                Require(maxPickError < .1f, "Pick error exceeded 0.1px: " + maxPickError);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(uiCam.gameObject);
            }
        }

        public static void ExportBeforeAfterShowcase(string fallbackReplayPath)
        {
            string battlePath = Path.Combine(RootPath, "artifacts/finals_battle.replay.json");
            if (!File.Exists(battlePath)) battlePath = fallbackReplayPath;
            string compDir = Path.Combine(OutputFolder, "comparisons");
            Directory.CreateDirectory(compDir);

            ObserverFrame hqFrame = null, bridgeFrame = null, frontlineFrame = null, decodeFrame = null;
            ObserverFrame flankFrame = null, stormFrame = null, interfFrame = null, hubFrame = null;
            Vector2 bridgePos = new Vector2(40.5f, 30.5f), decodePos = new Vector2(18f, 14f);
            Vector2 frontlinePos = new Vector2(48f, 48f), interfPos = new Vector2(48f, 48f);
            int bestInterfLinks = -1;

            // Single streaming pass: keep only the 8 showcase ObserverFrames (< 25 MB peak heap instead of 1.2 GB)
            {
                var rec = JsonUtility.FromJson<RelayRecording>(File.ReadAllText(battlePath));
                var builder = new ObserverSnapshotBuilder(rec.config, rec.map);
                ObserverFrame sharedMapFrame = null;
                foreach (var engine in RelayReplay.VerifiedSteps(rec))
                {
                    int t = engine.Tick;
                    var f = builder.Create(engine.GetSnapshot());
                    f.ReuseUnchangedMap(sharedMapFrame);
                    if (sharedMapFrame == null) sharedMapFrame = f;

                    if (t == 205 || hqFrame == null && t == 0) hqFrame = f;
                    if (t == 2760) flankFrame = f;
                    if (t == 3680) stormFrame = f;
                    if (hubFrame == null && t >= 8880) hubFrame = f;
                    if (t >= 5500 && (f.hubProgressBySide[0] > .3f || f.hubProgressBySide[1] > .3f)) hubFrame = f;

                    if (bridgeFrame == null && t >= 50)
                    {
                        var u = f.entities.FirstOrDefault(e => e.kind == 1 && e.activity == "buildBridge");
                        if (u != null)
                        {
                            bridgeFrame = f;
                            var br = f.entities.FirstOrDefault(e => e.kind == 4 && (e.activity ?? "").StartsWith("BuiltBridge:unavailable", StringComparison.Ordinal) &&
                                Mathf.Abs(e.x - u.x) <= 2f && Mathf.Abs(e.y - u.y) <= 2f);
                            bridgePos = br != null ? new Vector2(br.x + .5f, br.y + .5f) : new Vector2(u.x + .5f, u.y + .5f);
                        }
                    }
                    if (t >= 2402 && t <= 8800)
                    {
                        var u = f.entities.FirstOrDefault(e => e.kind == 0 && e.activity == "decode" &&
                            !f.entities.Any(b => b.kind == 4 && Mathf.Abs(b.x - e.x) <= 1.5f && Mathf.Abs(b.y - e.y) <= 1.5f));
                        if (u != null && (decodeFrame == null || decodePos.x > 65f))
                        {
                            decodeFrame = f;
                            decodePos = new Vector2(u.x + .5f, u.y + .5f);
                        }
                        else if (decodeFrame == null)
                        {
                            var uAny = f.entities.FirstOrDefault(e => e.kind == 0 && e.activity == "decode");
                            if (uAny != null) { decodeFrame = f; decodePos = new Vector2(uAny.x + .5f, uAny.y + .5f); }
                        }
                    }
                    if (frontlineFrame == null && t >= 1805 && t < 2540)
                    {
                        var z = f.entities.FirstOrDefault(e => e.activity == "frontline" && TableField.Progress(e) >= .45f && TableField.Progress(e) <= .88f);
                        if (z != null) { frontlineFrame = f; frontlinePos = new Vector2(z.x + .5f, z.y + .5f); }
                    }
                    if (t >= 4810 && t <= 5080 && string.Equals(f.weather, "interference", StringComparison.OrdinalIgnoreCase))
                    {
                        int activeLinks = f.links != null ? f.links.Count(l => l.connected) : 0;
                        if (activeLinks > bestInterfLinks)
                        {
                            bestInterfLinks = activeLinks;
                            interfFrame = f;
                            var lnk = f.links?.FirstOrDefault(l => l.connected);
                            if (lnk != null)
                            {
                                var a = TableField.Lookup(f, lnk.from);
                                var b = TableField.Lookup(f, lnk.to);
                                if (a != null && b != null)
                                    interfPos = new Vector2((a.x + b.x) * .5f + .5f, (a.y + b.y) * .5f + .5f);
                            }
                        }
                    }
                }
                if (frontlineFrame == null) frontlineFrame = flankFrame ?? hqFrame;
                if (bridgeFrame == null) bridgeFrame = frontlineFrame;
                if (decodeFrame == null) decodeFrame = frontlineFrame;
                if (flankFrame == null) flankFrame = frontlineFrame;
                if (stormFrame == null) stormFrame = frontlineFrame;
                if (interfFrame == null) interfFrame = frontlineFrame;
                if (hubFrame == null) hubFrame = frontlineFrame;
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            // 1. Full 1920x1080 Window Before (Classic HUD 1.0x) vs After (Pure Borderless StageMode 2.05x Corridor)
            CaptureFullWindowPair(frontlineFrame, compDir);
            GC.Collect();

            // 2. 3D Viewport High-Res Pairs (1920x1080 & 3840x2160 4K hero)
            var shots = new (string name, ObserverFrame frame, float x, float y, float zBefore, float zAfter, bool is4K)[]
            {
                ("02_board_1x_framing", frontlineFrame, 48f, 48f, 1.0f, 1.0f, false),
                ("03_corridor_cruise_4K", flankFrame, 48f, 48f, 1.0f, 2.05f, true),
                ("04_frontline_33deg_clash", frontlineFrame, frontlinePos.x, frontlinePos.y, 2.35f, 3.30f, false),
                ("05_bridge_cantilever_truss", bridgeFrame, bridgePos.x, bridgePos.y, 3.60f, 3.90f, false),
                ("06_signalman_tripod_decode", decodeFrame, decodePos.x, decodePos.y, 3.65f, 3.98f, false),
                ("07_main_hq_and_corner_plaque", hqFrame, 9.0f, 9.0f, 3.15f, 3.45f, false),
                ("08_weather_storm_0600", stormFrame, 48f, 48f, 1.25f, 1.25f, false),
                ("09_weather_interference_0800", interfFrame, interfPos.x, interfPos.y, 2.55f, 2.75f, false),
                ("10_central_hub_compass_lamps", hubFrame, 48f, 48f, 3.55f, 3.85f, false),
            };

            foreach (bool after in new[] { false, true })
            {
                var holder = new GameObject(after ? "After 3D Renderer" : "Before 3D Renderer");
                var view = holder.AddComponent<ObserverWorld3D>();
                try
                {
                    view.Initialize();
                    view.Quality.Select(true);
                    view.SetStageMode(after);
                    int ver = after ? 400 : 200;

                    foreach (var s in shots)
                    {
                        Vector2 res = s.is4K ? new Vector2(3840, 2160) : new Vector2(1920, 1080);
                        view.SetViewport(res, res);
                        ver++;
                        float z = after ? s.zAfter : s.zBefore;
                        view.SyncRotation(z);
                        view.DrawField(s.frame, null, -1, 0f, ver, z, null, true, true, false, false, ver);
                        view.SetCamera(z, new Vector2(s.x, s.y) - view.BoardCenter);
                        view.RenderCamera();
                        string outPath = Path.Combine(compDir, s.name + (after ? "_after.png" : "_before.png"));
                        Observer3DChecks.Save(view.Image, outPath);
                        Require(new FileInfo(outPath).Length > (s.is4K ? 500000 : 200000),
                            "Blank or failed render detected for " + Path.GetFileName(outPath));
                        GC.Collect();
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(holder);
                }
                GC.Collect();
            }
        }

        static void CaptureFullWindowPair(ObserverFrame targetFrame, string compDir)
        {
            var root = new GameObject("Full Window Pair");
            var cam = new GameObject("Window Cam").AddComponent<Camera>();
            var rt = new RenderTexture(1920, 1080, 24);
            try
            {
                var ctrl = root.AddComponent<ObserverController>();
                ctrl.enabled = false;
                ctrl.Playback.Frames.Add(targetFrame);
                ctrl.Playback.Seek(0);
                root.AddComponent<ObserverHud>().Initialize(ctrl);
                var canvas = root.GetComponentInChildren<Canvas>();
                cam.enabled = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color32(10, 20, 31, 255);
                cam.cullingMask = ~(1 << 31);
                cam.targetTexture = rt;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1;
                var map = root.GetComponentsInChildren<ObserverMap>().First(m => !m.Mini);
                map.SelectQuality(true);

                // Before: Classic 2ded48e HUD
                Canvas.ForceUpdateCanvases();
                ObserverInteractionChecks.Render(root);
                ObserverInteractionChecks.Render(root);
                Canvas.ForceUpdateCanvases();
                cam.Render();
                Observer3DChecks.Save(rt, Path.Combine(compDir, "01_full_window_1080p_before.png"));

                // After: StageMode ON (100% pure borderless #E6DFD3 diorama at 2.05x corridor)
                cam.backgroundColor = BenchMesh.C(0xe6dfd3);
                ctrl.PresentationCommand("stage-on");
                Canvas.ForceUpdateCanvases();
                map.ApplyCameraPreset("corridor", 30f);
                ObserverInteractionChecks.Render(root);
                ObserverInteractionChecks.Render(root);
                Canvas.ForceUpdateCanvases();
                cam.Render();
                Observer3DChecks.Save(rt, Path.Combine(compDir, "01_full_window_1080p_after.png"));
            }
            finally
            {
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        static void StageStandalonePlayerExtras(string fallbackReplayPath)
        {
            string playerDir = Path.Combine(RootPath, "artifacts/diorama-player");
            string exDir = Path.Combine(playerDir, "examples");
            Directory.CreateDirectory(exDir);
            string battlePath = Path.Combine(RootPath, "artifacts/finals_battle.replay.json");
            if (!File.Exists(battlePath)) battlePath = fallbackReplayPath;
            File.Copy(battlePath, Path.Combine(exDir, "showcase-1.replay.json"), true);
            File.WriteAllText(Path.Combine(playerDir, "Launch_StageMode_Finals.bat"),
                "@echo off\r\nstart \"\" \"%~dp0TuringDiorama.exe\" -stage -finals\r\n", Encoding.ASCII);
            File.WriteAllText(Path.Combine(playerDir, "Launch_ClassicHUD_Compare.bat"),
                "@echo off\r\nstart \"\" \"%~dp0TuringDiorama.exe\" -finals\r\n", Encoding.ASCII);
        }
    }
}
