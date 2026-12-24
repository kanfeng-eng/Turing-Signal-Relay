using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TuringSignalRelay.Editor
{
    public static class Observer3DChecks
    {
        public static void Run()
        {
            string rootPath = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string output = Path.Combine(rootPath, "artifacts/3d-checks");
            Directory.CreateDirectory(output);
            var root = new GameObject("3D observer checks");
            var capture = new RenderTexture(1600, 1000, 24);
            var camera = new GameObject("UI capture").AddComponent<Camera>();
            try
            {
                var source = root.AddComponent<ObserverController>();
                source.enabled = false;
                source.LoadDemo();
                root.AddComponent<ObserverHud>().Initialize(source);
                var view = root.GetComponentInChildren<ObserverWorld3D>();
                Require(view != null, "Main viewport did not load 3D resources.");
                // P0 inspects the original imported clips, prefab hierarchy and skinned mesh.
                root.GetComponentsInChildren<ObserverMap>().First(m => !m.Mini).Diorama = false;
                var duel = RelayDuelDefinition.Map();
                var terrain = duel.rows.SelectMany(row => row.Select(cell => cell - '0')).ToArray();
                var land = ObserverValley.FrameArea(96, 96, terrain, true);
                Require(land == new Rect(30, 30, 36, 36), "Decisive framing must preserve a visible water border.");
                Require(view.SetViewport(new Vector2(192, 96), new Vector2(3840, 1920)) &&
                    view.Image.width == 2560 && view.Image.height == 1280,
                    "The widescreen observer must render without stretching the tactical surface.");
                var webWide = ObserverWorld3D.TargetSize(new Vector2(3840, 1920), true);
                var webSquare = ObserverWorld3D.TargetSize(new Vector2(4096, 4096), true);
                Require(webWide == new Vector2Int(1920, 960) && webSquare.x * webSquare.y <= 2500000 &&
                    webSquare.x == webSquare.y && webSquare.x % 2 == 0, "WebGL drawing buffer exceeds budget.");
                var wide = view.Image;
                view.SetViewport(new Vector2(192, 96), new Vector2(2556, 1278));
                Require(view.Image == wide, "A tiny resize immediately rebuilt the render texture.");
                System.Threading.Thread.Sleep(140);
                view.SetViewport(new Vector2(192, 96), new Vector2(2556, 1278));
                Require(view.Image.width == 2556 && view.Image.height == 1278, "A stable resize did not commit.");
                ObserverInteractionChecks.Render(root);
                var animations = UnityEngine.Object.FindObjectsByType<Animation>(FindObjectsSortMode.None);
                var animation = animations.FirstOrDefault(value => value.GetClip("Walk") != null);
                Require(animation != null, "No animated character instance.");
                Require(animation.GetComponentsInChildren<SkinnedMeshRenderer>().All(value => value.sharedMaterial.mainTexture != null),
                    "Character texture atlas was not persisted.");
                foreach (string name in new[] { "Idle", "Walk", "Work", "React" })
                    Require(animation.GetClip(name) != null && animation.GetClip(name).legacy, "Missing saved animation " + name);
                var bones = animation.GetComponentsInChildren<Transform>();
                animation.Play("Walk"); animation["Walk"].speed = 0;
                animation["Walk"].time = .1f; animation.Sample();
                var first = bones.Select(value => value.localRotation).ToArray();
                animation["Walk"].time = .45f; animation.Sample();
                Require(bones.Where((value, i) => Quaternion.Angle(first[i], value.localRotation) > 1).Any(), "Walk clip did not move the skeleton.");
                source.Playback.Playing = true;
                source.Playback.Advance(.05);
                float fraction = source.Playback.Fraction;
                source.Playback.Playing = false;
                Require(fraction > 0 && source.Playback.Fraction == fraction, "Pause changed the sub-tick pose.");
                ObserverInteractionChecks.Run();
                var config = JsonUtility.FromJson<RelayConfig>(File.ReadAllText(Path.Combine(rootPath, "fixtures/protocol/relay-full-config.json")));
                var mapData = JsonUtility.FromJson<RelayMapData>(File.ReadAllText(Path.Combine(rootPath, "fixtures/world/map-v1.json")));
                var engine = new RelayMatchEngine(config, mapData);
                engine.Step(new RelayCommandBatch { protocolVersion = 2, type = "relay-commands", side = 0, tick = 0,
                    actions = new[] { new RelayCommand { unitId = 0, action = "moveTo", x = 9, y = 8 } } }, null);
                for (int i = 0; i < 4; i++) engine.Step(null, null);
                var state = engine.GetSnapshot();
                string authoritativeHash = engine.StateHash();
                var frame = new ObserverSnapshotBuilder(config, mapData).Create(state);
                var walker = frame.entities.First(value => value.id == 0);
                var ferry = frame.entities.First(value => (value.activity ?? "").StartsWith("Ferry:", StringComparison.Ordinal));
                Require(ferry.activity == "Ferry:unavailable" && ferry.label.Contains("已关闭"), "Closed ferry was marked as passable.");
                Require(state.units[0].x == 8 && Math.Abs(walker.x - (8 + 4f / 9)) < .001f && walker.activity == "move",
                    "Walking display did not interpolate the authoritative road edge.");
                Require(engine.StateHash() == authoritativeHash, "Presentation changed authoritative state.");
                view.Draw(frame, null, -1, 0, 987);
                var world = root.transform.Find("Relay 3D world");
                var roster = world.Find("Arena/Actors");
                var bridge = roster.Find("Entity 2000004");
                Require(bridge.Find("Construction marker").gameObject.activeSelf &&
                    !bridge.Find("building_bridge_A(Clone)").gameObject.activeSelf, "An unbuilt bridge was rendered as complete.");
                frame.entities.First(value => value.id == 2000004).activity = "BuiltBridge:available";
                view.Draw(frame, null, -1, 0, 987);
                Require(bridge.Find("building_bridge_A(Clone)").gameObject.activeSelf, "Completed bridge did not become visible.");
                view.Draw(frame, null, 1, 0, 987);
                Require(!roster.Find("Entity 0").gameObject.activeSelf, "Hidden enemy model remained visible.");
                view.Draw(frame, null, -1, 0, 987);
                var person = roster.Find("Entity 0");
                Vector3 from = person.localPosition;
                // Five legal ticks complete the remaining 5/9 of the road edge. Keep the prior snapshot intact.
                for (int i = 0; i < 5; i++) engine.Step(null, null);
                var last = frame;
                frame = new ObserverSnapshotBuilder(config, mapData).Create(engine.GetSnapshot());
                frame.ReuseUnchangedMap(last);
                view.Draw(frame, null, -1, 0, 987, true);
                System.Threading.Thread.Sleep(100);
                view.Draw(frame, null, -1, 0, 987, true);
                Require(person.localPosition.x > from.x && person.localPosition.x < from.x + 5f / 9, "Live snapshots were not interpolated.");
                Vector3 held = person.localPosition;
                view.Draw(frame, null, -1, 0, 987, false, true);
                Require(person.localPosition == held, "Holding live view moved a model.");
                var jump = new ObserverSnapshotBuilder(config, mapData).Create(engine.GetSnapshot());
                jump.ReuseUnchangedMap(frame);
                jump.tick += 5;
                jump.entities.First(value => value.id == 0).x += 2;
                view.Draw(jump, null, -1, 0, 987, true);
                Require(Mathf.Abs(person.localPosition.x - from.x - 5f / 9 - 2) < .0001f, "Illegal live jump was blended.");

                string replay = Path.Combine(rootPath, "artifacts/showcase-20261127/series/game-1/relay.replay.json");
                if (File.Exists(replay))
                {
                    source.LoadReplay(replay);
                    Require(source.Error == "", source.Error);
                    source.Playback.Seek(3000);
                }
                ObserverInteractionChecks.Render(root);
                Save(view.Image, Path.Combine(output, "world.png"));
                var canvas = root.GetComponentInChildren<Canvas>();
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.055f, .105f, .15f);
                camera.cullingMask = ~(1 << 31);
                camera.targetTexture = capture;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1;
                ObserverInteractionChecks.Render(root);
                ObserverInteractionChecks.Render(root);
                Canvas.ForceUpdateCanvases();
                camera.Render();
                Save(capture, Path.Combine(output, "observer.png"));
                var map = root.GetComponentsInChildren<ObserverMap>().First(value => !value.Mini);
                map.Selected = source.Frame.entities.First(value => value.kind == 0).id;
                map.Follow = true;
                var viewport = (RectTransform)map.transform;
                map.OnScroll(new UnityEngine.EventSystems.PointerEventData(root.GetComponentInChildren<UnityEngine.EventSystems.EventSystem>()) {
                    position = RectTransformUtility.WorldToScreenPoint(camera, viewport.TransformPoint(viewport.rect.center)),
                    pointerPressRaycast = new UnityEngine.EventSystems.RaycastResult { module = canvas.GetComponent<GraphicRaycaster>() },
                    scrollDelta = new Vector2(0, 15) });
                ObserverInteractionChecks.Render(root);
                camera.Render();
                Require(map.Follow && ((RectTransform)viewport.Find("World/Entity " + map.Selected)).anchoredPosition.magnitude < .1f,
                    "Close-up lost the followed unit.");
                Save(capture, Path.Combine(output, "observer-close.png"));
                CheckZoom(source, config, mapData, camera, output);
                CheckDisplays(root, camera, output);
                File.WriteAllText(Path.Combine(output, "CHECKS.json"), "{\"status\":\"passed\",\"savedAnimationClips\":4,\"walkSkeleton\":true,\"pauseFraction\":true,\"interactionRegression\":true,\"edgeInterpolation\":true,\"bridgeVisibility\":true,\"hiddenModels\":true,\"liveInterpolationAndHold\":true,\"zoomSharpness\":true,\"pausedPose\":true,\"hudSizes\":4,\"stateHashUnchanged\":true}");
                Debug.Log("OBSERVER_3D_CHECKS_PASSED");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
                capture.Release(); UnityEngine.Object.DestroyImmediate(capture);
            }
        }

        private static void CheckZoom(ObserverController source, RelayConfig config, RelayMapData mapData, Camera camera, string output)
        {
            // Move away from the overlapping units and tent at spawn before measuring the silhouette.
            var engine = new RelayMatchEngine(config, mapData);
            var snapshots = new ObserverSnapshotBuilder(config, mapData);
            var frames = new ObserverFrame[61];
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = snapshots.Create(engine.GetSnapshot());
                if (i == frames.Length - 1) break;
                engine.Step(i == 0 ? new RelayCommandBatch { protocolVersion = 2, type = "relay-commands", side = 0, tick = 0,
                    actions = new[] { new RelayCommand { unitId = 0, action = "moveTo", x = 18, y = 8 } } } : null, null);
            }
            string hash = engine.StateHash();
            source.LoadReplayText(JsonUtility.ToJson(new ObserverRecording { type = "observer-recording", replayVersion = 1,
                ticksPerSecond = 10, frames = frames }));
            Require(source.Error == "", source.Error);
            source.Playback.Seek(frames.Length - 1);
            source.Playback.Playing = false;
            var root = source.gameObject;
            var map = root.GetComponentsInChildren<ObserverMap>().First(m => !m.Mini);
            var canvas = map.GetComponentInParent<Canvas>();
            var viewport = (RectTransform)map.transform;
            var terrain = (RectTransform)viewport.Find("World/Terrain");
            var world = root.transform.Find("Relay 3D world");
            var tactical = world.GetComponentInChildren<Camera>();
            var view = map.GetComponent<ObserverWorld3D>();
            ObserverInteractionChecks.Render(root);
            map.Selected = 0;
            map.Follow = true;
            ObserverInteractionChecks.Render(root);
            var actor = world.Find("Arena/Actors/Entity 0");
            var mesh = new Mesh();
            float top = float.MinValue, bottom = float.MaxValue;
            foreach (var body in actor.Find("Person").GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                body.BakeMesh(mesh);
                foreach (var vertex in mesh.vertices)
                {
                    float y = tactical.WorldToViewportPoint(body.transform.TransformPoint(vertex)).y;
                    top = Mathf.Max(top, y);
                    bottom = Mathf.Min(bottom, y);
                }
            }
            UnityEngine.Object.DestroyImmediate(mesh);
            float bodyHeight = (top - bottom) * tactical.orthographicSize;
            Vector2 center = RectTransformUtility.WorldToScreenPoint(camera, viewport.TransformPoint(viewport.rect.center));
            var pointer = new UnityEngine.EventSystems.PointerEventData(root.GetComponentInChildren<UnityEngine.EventSystems.EventSystem>())
            {
                position = center,
                pointerPressRaycast = new UnityEngine.EventSystems.RaycastResult { module = canvas.GetComponent<GraphicRaycaster>() }
            };
            var table = new System.Text.StringBuilder("tick,unit,zoom,rt_width,rt_height,ortho_size,body_px,click_error_px,edge_rms,crop_rms,hash\n");
            var initialSize = tactical.orthographicSize;
            var bones = actor.GetComponentsInChildren<Transform>();
            var pose = bones.Select(b => b.localToWorldMatrix).ToArray();
            RenderTexture initialTarget = view.Image;
            Texture2D reference = null;
            float previousZoom = 1;
            foreach (float zoom in new[] { 1f, 2f, 2.8f, 4f })
            {
                pointer.scrollDelta = Vector2.up * ((zoom / previousZoom - 1) / .12f);
                map.OnScroll(pointer);
                ObserverInteractionChecks.Render(root);
                camera.Render();
                string name = zoom.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "x";
                Save(camera.targetTexture, Path.Combine(output, "focus-" + name + ".png"));
                Vector2 ScreenPoint(Vector2 local) => RectTransformUtility.WorldToScreenPoint(camera, terrain.TransformPoint(local));
                Vector2 origin = ScreenPoint(terrain.rect.min), span = ScreenPoint(terrain.rect.max) - origin;
                var projected = tactical.WorldToViewportPoint(actor.position + Vector3.up * (1.6f - actor.localPosition.y));
                float error = (origin + Vector2.Scale(span, (Vector2)projected) - center).magnitude;
                float pixels = bodyHeight * span.y / tactical.orthographicSize;
                Require(Mathf.Abs(tactical.orthographicSize * zoom - initialSize) < .001f &&
                    terrain.rect.size == viewport.rect.size && view.Image == initialTarget, "Zoom resized the display or failed to reframe the camera.");
                Require(!source.Playback.Playing && source.Frame.tick == frames.Length - 1 &&
                    bones.Select((b, i) => b.localToWorldMatrix.Equals(pose[i])).All(same => same), "Paused zoom changed the pose.");
                var patch = SampleActor(view.Image, projected, span);
                File.WriteAllBytes(Path.Combine(output, "actor-" + name + ".png"), patch.EncodeToPNG());
                if (reference == null) reference = patch;
                float edge = EdgeRms(patch, pixels), crop = EdgeRms(reference, pixels, zoom);
                if (patch != reference) UnityEngine.Object.DestroyImmediate(patch);
                if (zoom > 1) Require(edge > crop, $"No new edge detail at {name}: {edge} vs 1x crop {crop}.");
                Debug.Log($"P0_ZOOM {name} center={center} viewport={span} RT={view.Image.width}x{view.Image.height} ortho={tactical.orthographicSize} px={pixels} error={error} edge={edge} crop={crop}");
                map.Selected = -1;
                map.OnPointerClick(pointer);
                Require(map.Selected == 0 && error < .1f, $"Click missed the actor at {name}, error {error} px");
                table.AppendLine(FormattableString.Invariant($"{source.Frame.tick},0,{zoom:0.#},{view.Image.width},{view.Image.height},{tactical.orthographicSize:F5},{pixels:F3},{error:F5},{edge:F4},{crop:F4},{hash}"));
                previousZoom = zoom;
            }
            UnityEngine.Object.DestroyImmediate(reference);
            Require(engine.StateHash() == hash, "Zoom changed the authoritative state.");
            File.WriteAllText(Path.Combine(output, "zoom.csv"), table.ToString());
        }

        // Sample only the 3D surface. HUD text can overlap the unit and artificially boost edge contrast.
        private static Texture2D SampleActor(RenderTexture image, Vector2 uv, Vector2 extent)
        {
            var previous = RenderTexture.active;
            var pixels = new Texture2D(image.width, image.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = image;
                pixels.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0);
                var patch = new Texture2D(97, 97, TextureFormat.RGB24, false);
                for (int y = 0; y < 97; y++)
                for (int x = 0; x < 97; x++)
                    patch.SetPixel(x, y, pixels.GetPixelBilinear(uv.x + (x - 48) / extent.x, uv.y + (y - 48) / extent.y));
                return patch;
            }
            finally { RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(pixels); }
        }

        private static float EdgeRms(Texture2D patch, float height, float magnification = 1)
        {
            int r = Mathf.Clamp(Mathf.CeilToInt(height * .65f), 2, 47);
            float Luma(int x, int y) => patch.GetPixelBilinear(.5f + x / (patch.width * magnification),
                .5f + y / (patch.height * magnification)).grayscale;
            float sum = 0;
            for (int y = -r; y < r; y++)
            for (int x = -r; x < r; x++)
            {
                float luma = Luma(x, y);
                float dx = Luma(x + 1, y) - luma, dy = Luma(x, y + 1) - luma;
                sum += dx * dx + dy * dy;
            }
            return 255 * Mathf.Sqrt(sum / (8 * r * r));
        }

        internal static void CheckDisplays(GameObject root, Camera camera, string output)
        {
            var original = camera.targetTexture;
            var canvas = root.GetComponentInChildren<Canvas>();
            var map = root.GetComponentsInChildren<ObserverMap>().First(m => !m.Mini);
            var viewport = (RectTransform)map.transform;
            foreach (var size in new[] { new Vector2Int(1366, 768), new Vector2Int(1920, 1080), new Vector2Int(3840, 2160), new Vector2Int(390, 844) })
            {
                var buffer = new RenderTexture(size.x, size.y, 24);
                try
                {
                    camera.targetTexture = buffer;
                    ObserverInteractionChecks.Render(root);
                    ObserverInteractionChecks.Render(root);
                    System.Threading.Thread.Sleep(140);
                    ObserverInteractionChecks.Render(root);
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    var rect = ((RectTransform)canvas.transform).rect;
                    var target = map.GetComponent<ObserverWorld3D>().Image;
                    Debug.Log($"P0_HUD {size} canvas={rect.size} scale={canvas.scaleFactor} viewport={viewport.rect.size} RT={target.width}x{target.height}");
                    Save(buffer, Path.Combine(output, $"hud-{size.x}x{size.y}.png"));
                    Require(Mathf.Abs(rect.width * canvas.scaleFactor - size.x) < 1 && Mathf.Abs(rect.height * canvas.scaleFactor - size.y) < 1,
                        "Canvas scale does not match the drawing buffer.");
                    var expected = ObserverWorld3D.TargetSize(viewport.rect.size * canvas.scaleFactor, false);
                    Require(Mathf.Abs(target.width - expected.x) <= 2 && Mathf.Abs(target.height - expected.y) <= 2,
                        "Render texture did not settle at physical pixel size.");
                    Require(viewport.rect.width > 0 && viewport.rect.height > 0 &&
                        ((RectTransform)viewport.Find("World/Terrain")).rect.size == viewport.rect.size, "3D surface clipped after resize.");
                    foreach (var button in canvas.GetComponentsInChildren<Button>())
                    {
                        if (button.GetComponentInParent<ScrollRect>() != null) continue;
                        var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(canvas.transform, button.transform);
                        Require(bounds.min.x >= rect.xMin - 1 && bounds.max.x <= rect.xMax + 1 &&
                            bounds.min.y >= rect.yMin - 1 && bounds.max.y <= rect.yMax + 1, "Clipped control: " + button.name);
                        var text = button.GetComponentInChildren<Text>();
                        Require(text.cachedTextGenerator.characterCountVisible >= text.text.Length, "Clipped glyphs: " + button.name);
                    }
                }
                finally
                {
                    camera.targetTexture = original;
                    buffer.Release();
                    UnityEngine.Object.DestroyImmediate(buffer);
                }
            }
        }

        internal static void Save(RenderTexture texture, string path)
        {
            var previous = RenderTexture.active;
            var pixels = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = texture;
                pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(pixels); }
        }

        private static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
    }
}
