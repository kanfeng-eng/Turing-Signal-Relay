using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TuringSignalRelay.Editor
{
    public static class ObserverInteractionChecks
    {
        public static void Run()
        {
            var root = new GameObject("Observer interaction checks");
            string replay = Path.Combine(Path.GetTempPath(), "observer-switch-" + Guid.NewGuid() + ".json");
            try
            {
                var controller = root.AddComponent<ObserverController>();
                controller.enabled = false;
                controller.LoadDemo();
                root.AddComponent<ObserverHud>().Initialize(controller);
                var canvas = root.GetComponentInChildren<Canvas>();
                canvas.GetComponent<CanvasScaler>().enabled = false;
                canvas.renderMode = RenderMode.WorldSpace;
                var canvasRect = (RectTransform)canvas.transform;
                var maps = root.GetComponentsInChildren<ObserverMap>();
                var map = Array.Find(maps, value => !value.Mini);
                var mini = Array.Find(maps, value => value.Mini);
                foreach (var size in new[] { new Vector2(960, 600), new Vector2(1024, 768), new Vector2(1280, 800), new Vector2(1920, 1080), new Vector2(2560, 1440),
                    new Vector2(1366, 768), new Vector2(3840, 2160), new Vector2(390, 844) })
                {
                    canvasRect.sizeDelta = new Vector2(960, size.y * 960 / size.x);
                    Render(root);
                    foreach (var button in root.GetComponentsInChildren<Button>())
                    {
                        if (button.transform.parent != canvas.transform)
                            continue;
                        var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(canvasRect, (RectTransform)button.transform);
                        Require(bounds.min.x >= canvasRect.rect.xMin - 1 && bounds.max.x <= canvasRect.rect.xMax + 1, "Toolbar clipped at " + size);
                    }
                    Require(((RectTransform)map.transform).rect.width > 0 && ((RectTransform)map.transform).rect.height > 0, "Map has no visible area.");
                    var panel = root.GetComponentInChildren<ScrollRect>();
                    float scrollRange = panel.content.rect.height - panel.viewport.rect.height;
                    panel.verticalNormalizedPosition = Mathf.Clamp01(1 - -((RectTransform)mini.transform).anchoredPosition.y / scrollRange);
                    Canvas.ForceUpdateCanvases();
                    var miniBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(panel.viewport, (RectTransform)mini.transform);
                    Require(miniBounds.min.y >= panel.viewport.rect.yMin - 1 && miniBounds.max.y <= panel.viewport.rect.yMax + 1, "Minimap cannot be reached by scrolling.");
                    panel.verticalNormalizedPosition = 1;
                }
                canvasRect.sizeDelta = new Vector2(960, 600);
                Render(root);
                var world = (RectTransform)map.transform.Find("World");
                var unit = (RectTransform)world.Find("Entity " + controller.Frame.entities[0].id);
                var input = new PointerEventData(root.GetComponentInChildren<EventSystem>());
                input.position = RectTransformUtility.WorldToScreenPoint(null, unit.position);
                map.OnPointerClick(input);
                Require(map.Selected == controller.Frame.entities[0].id, "Click did not select the nearest unit.");
                Render(root);
                Require(world.Find("Selected vision").gameObject.activeSelf, "Selected unit vision ring was not displayed.");
                map.Follow = true;
                controller.Playback.Seek(100);
                Render(root);
                unit = (RectTransform)world.Find("Entity " + map.Selected);
                Require((world.anchoredPosition + unit.anchoredPosition).magnitude < .1f, "Selected unit is not centered while following.");
                var view3D = map.GetComponent<ObserverWorld3D>();
                var camera = root.transform.Find("Relay 3D world/Tactical camera").GetComponent<Camera>();
                var viewport = (RectTransform)map.transform;
                Vector2 MapPoint(float x, float z) => view3D.Project(x - .5f, z - .5f);
                Vector2 GroundAt(Vector2 local)
                {
                    var uv = new Vector3(.5f + local.x / viewport.rect.width, .5f + local.y / viewport.rect.height, 0);
                    Ray ray = camera.ViewportPointToRay(uv);
                    Require(new Plane(Vector3.up, 0).Raycast(ray, out float hit), "Pointer ray missed the board.");
                    Vector3 point = camera.transform.parent.InverseTransformPoint(ray.GetPoint(hit));
                    return new Vector2(point.x, point.z);
                }
                var before = unit.anchoredPosition;
                Vector2 cursor = new Vector2(40, 20);
                input.position = RectTransformUtility.WorldToScreenPoint(null, viewport.TransformPoint(viewport.rect.center + cursor));
                input.delta = new Vector2(40, 20);
                map.OnDrag(input);
                Render(root);
                Require(!map.Follow && (unit.anchoredPosition - before - input.delta).magnitude < .1f, "Drag did not pan exactly or cancel follow.");
                var terrain = (RectTransform)world.Find("Terrain");
                var anchor = GroundAt(cursor);
                float initialSize = camera.orthographicSize;
                float extent = (MapPoint(49, 48) - MapPoint(48, 48)).magnitude;
                input.scrollDelta = new Vector2(0, 1);
                map.OnScroll(input);
                Render(root);
                Require(camera.orthographicSize < initialSize && (MapPoint(49, 48) - MapPoint(48, 48)).magnitude > extent &&
                    terrain.rect.size == viewport.rect.size, "Scroll must magnify the camera projection inside a fixed viewport.");
                Require((GroundAt(cursor) - anchor).magnitude < .005f, "Zoom moved the point under the cursor.");
                Require(((RectTransform)world.Find("Selected vision")).anchoredPosition == view3D.Project(controller.Frame.entities[0], .2f),
                    "Selected vision ring drifted.");
                Require((unit.anchoredPosition - view3D.Project(controller.Frame.entities[0], 1.6f)).magnitude < .01f, "Unit label drifted.");
                input.scrollDelta = Vector2.up * 30;
                map.OnScroll(input);
                Render(root);
                Require((GroundAt(cursor) - anchor).magnitude < .005f && Mathf.Abs(camera.orthographicSize * 4 - initialSize) < .001f,
                    "Max zoom drifted from the cursor.");
                input.scrollDelta = Vector2.down * 30;
                map.OnScroll(input);
                Render(root);
                Require((GroundAt(cursor) - anchor).magnitude < .005f && Mathf.Abs(camera.orthographicSize * .5f - initialSize) < .001f,
                    "Min zoom drifted from the cursor.");
                var miniRect = (RectTransform)mini.transform;
                Vector2 miniCenter = RectTransformUtility.WorldToScreenPoint(null, miniRect.TransformPoint(miniRect.rect.center));
                input.position = miniCenter;
                mini.OnPointerClick(input);
                Render(root);
                Require(MapPoint(48, 48).magnitude < .1f, "Minimap center did not center the main map.");
                input.position = miniCenter + new Vector2(25, 0);
                mini.OnPointerClick(input);
                Render(root);
                float miniScale = Mathf.Min(miniRect.rect.width, miniRect.rect.height) / 96;
                Require(MapPoint(48, 48).magnitude > 1 && MapPoint(48 + 25 / miniScale, 48).magnitude < .1f,
                    "Minimap did not center the clicked board point.");
                map.ResetCamera();
                Render(root);
                Require(MapPoint(48, 48).magnitude < .1f && Mathf.Abs(camera.orthographicSize - initialSize) < .001f, "Reset did not restore framing.");
                var panelAtEnd = root.GetComponentInChildren<ScrollRect>();
                Array.Find(root.GetComponentsInChildren<Button>(), button => button.name == "终局分账").onClick.Invoke();
                Render(root);
                Require(panelAtEnd.content.name == "双方分账内容" && panelAtEnd.verticalNormalizedPosition > .99f,
                    "Final score action did not open the breakdown from the top.");
                var sidebarButtons = root.GetComponentsInChildren<Button>();
                Array.Find(sidebarButtons, button => button.name == "观战来源").onClick.Invoke();
                Require(panelAtEnd.content.name == "观战来源内容" && panelAtEnd.GetComponentsInChildren<InputField>().Length == 3,
                    "Source tab did not expose the replay and live connection controls.");
                Array.Find(sidebarButtons, button => button.name == "战况").onClick.Invoke();
                Require(mini.gameObject.activeInHierarchy, "Overview tab did not restore the minimap.");
                controller.Playback.Seek(100);
                controller.SelectSide(0);
                Render(root);
                foreach (var entity in controller.Frame.entities)
                {
                    var view = world.Find("Entity " + entity.id);
                    if (!controller.Frame.Visible(entity, 0) && view != null)
                        Require(!view.gameObject.activeSelf, "Hidden entity remained visible.");
                }
                controller.SelectSide(-1);
                controller.Frame.eventFocusId = controller.Frame.entities[0].id;
                map.FollowEvents = true;
                Render(root);
                Require(map.Selected == controller.Frame.eventFocusId && map.Follow, "Event follow did not select its target.");
                // The pulse, ring and followed unit must share the current projection, including after a zoom.
                map.MotionEnabled = true;
                controller.Playback.Playing = true;
                controller.Playback.Advance(.11);
                controller.Frame.eventFocusId = controller.Frame.entities[0].id;
                Render(root);
                var pulse = world.Find("Battlefield event pulse").GetComponent<ObserverRangeRing>();
                Require(pulse.enabled && (pulse.rectTransform.anchoredPosition - view3D.Project(controller.Frame.entities[0], .2f)).magnitude < .01f,
                    "Event pulse drifted from its target.");
                controller.Playback.Playing = false;
                var replacement = JsonUtility.FromJson<ObserverFrame>(JsonUtility.ToJson(controller.Frame));
                replacement.tick = 0;
                replacement.entities[0].id = 100000;
                replacement.links = new ObserverLink[0];
                replacement.eventFocusId = -1;
                File.WriteAllText(replay, JsonUtility.ToJson(new ObserverRecording { type = "observer-recording", replayVersion = 1, ticksPerSecond = 10, frames = new[] { replacement } }));
                controller.LoadReplay(replay);
                Render(root);
                Require(map.Selected == -1 && !map.Follow && !map.FollowEvents, "Previous replay selection/follow leaked into a new recording.");
                Require(world.Find("Entity 100000") != null, "Replacement entity did not render.");
                Require(world.Find("Entity " + controller.Playback.Frames[0].eventFocusId) == null, "Stale selection sentinel was rendered.");
                int entities = 0;
                foreach (Transform child in world)
                    if (child.name.StartsWith("Entity ")) entities++;
                Require(entities == replacement.entities.Length, "Previous replay retained stale entity views.");
                Array.Find(sidebarButtons, button => button.name == "观战来源").onClick.Invoke();
                foreach (var field in root.GetComponentsInChildren<InputField>())
                {
                    if (field.contentType == InputField.ContentType.Password)
                    {
                        field.text = "observer-test-token";
                        Require(!field.textComponent.text.Contains("observer-test-token"), "Token was displayed as plain text.");
                    }
                }
                foreach (string address in new[] { "http://127.0.0.1/api/matches/example/snapshot", "https://example.com/snapshot" })
                {
                    controller.ConnectionSettings(address, "observer-test-token");
                    controller.ToggleConnection();
                    Require(controller.IsLive, "HTTP/HTTPS snapshot URL was rejected.");
                    controller.ToggleConnection();
                }
                controller.ConnectionSettings("file:///tmp/snapshot.json", "");
                controller.ToggleConnection();
                Require(!controller.IsLive && controller.Error.Length > 0, "Non-HTTP snapshot URL was accepted.");
                Debug.Log("OBSERVER_INTERACTION_CHECKS_PASSED sizes=8 selection drag zoom minimap follow visibility replay-reset token http-https");
            }
            finally
            {
                File.Delete(replay);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        internal static void Render(GameObject root)
        {
            Canvas.ForceUpdateCanvases();
            var hud = root.GetComponent<ObserverHud>();
            if (hud != null) typeof(ObserverHud).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hud, null);
            foreach (var map in root.GetComponentsInChildren<ObserverMap>())
                typeof(ObserverMap).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(map, null);
        }
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
