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
                var duel = RelayDuelDefinition.Map();
                var terrain = duel.rows.SelectMany(row => row.Select(cell => cell - '0')).ToArray();
                var land = ObserverValley.FrameArea(96, 96, terrain, true);
                Require(land == new Rect(30, 30, 36, 36), "Decisive framing must preserve a visible water border.");
                Require(view.SetViewport(192, 96) && view.Image.width == 1536 && view.Image.height == 768,
                    "The widescreen observer must render without stretching the tactical surface.");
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
                frame.tick += 5; walker.x += 2;
                view.Draw(frame, null, -1, 0, 987, true);
                System.Threading.Thread.Sleep(100);
                view.Draw(frame, null, -1, 0, 987, true);
                Require(person.localPosition.x > from.x && person.localPosition.x < from.x + 2, "Live snapshots were not interpolated.");
                Vector3 held = person.localPosition;
                view.Draw(frame, null, -1, 0, 987, false, true);
                Require(person.localPosition == held, "Holding live view moved a model.");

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
                camera.Render();
                Save(capture, Path.Combine(output, "observer.png"));
                var map = root.GetComponentsInChildren<ObserverMap>().First(value => !value.Mini);
                map.Selected = source.Frame.entities.First(value => value.kind == 0).id;
                map.Follow = true;
                map.OnScroll(new UnityEngine.EventSystems.PointerEventData(root.GetComponentInChildren<UnityEngine.EventSystems.EventSystem>()) {
                    scrollDelta = new Vector2(0, 15) });
                ObserverInteractionChecks.Render(root);
                camera.Render();
                Save(capture, Path.Combine(output, "observer-close.png"));
                File.WriteAllText(Path.Combine(output, "CHECKS.json"), "{\"status\":\"passed\",\"savedAnimationClips\":4,\"walkSkeleton\":true,\"pauseFraction\":true,\"interactionRegression\":true,\"edgeInterpolation\":true,\"bridgeVisibility\":true,\"hiddenModels\":true,\"liveInterpolationAndHold\":true}");
                Debug.Log("OBSERVER_3D_CHECKS_PASSED");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
                capture.Release(); UnityEngine.Object.DestroyImmediate(capture);
            }
        }

        private static void Save(RenderTexture texture, string path)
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
