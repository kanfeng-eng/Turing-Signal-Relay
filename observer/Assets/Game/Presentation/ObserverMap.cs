using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TuringSignalRelay
{
    public sealed class ObserverMap : MonoBehaviour, IScrollHandler, IDragHandler, IPointerClickHandler
    {
        private ObserverController controller;
        private RectTransform viewport, world;
        private RectTransform rangeRing;
        private ObserverRangeRing eventPulse;
        private int pulseTarget = -1, pulseTick = -1, pulseSeek = -1, pulseSide = -2;
        private float pulseStart;
        private const float PulseSeconds = .72f;
        private static readonly Color[] PulseColors = {
            new Color32(255, 147, 126, 255), new Color32(113, 212, 247, 255), new Color32(130, 226, 203, 255)
        };
        private RawImage ground;
        private ObserverWorld3D world3D;
        private Texture2D terrainTexture;
        private int[] terrainCells, terrainVisibility;
        private int terrainSide = -1;
        private ObserverFrame drawnFrame, drawnNext;
        private int drawnSide;
        private float drawnFraction, animateUntil;
        private bool drawnHold, drawnLive;
        private readonly Dictionary<int, RectTransform> units = new Dictionary<int, RectTransform>();
        private readonly List<RectTransform> links = new List<RectTransform>();
        private float zoom = 1;
        private Vector2 pan;
        public int Selected = -1;
        public bool Follow, FollowEvents;
        public bool StageMode { get; private set; }
        internal readonly DirectorController Director = new DirectorController();
        internal ObserverQuality Quality => world3D.Quality;

        public void SetStageMode(bool enabled)
        {
            if (StageMode == enabled) return;
            StageMode = enabled;
            Director.StageMode = enabled;
            if (world3D != null)
            {
                world3D.SetStageMode(enabled);
                if (enabled)
                {
                    Quality.Select(true);
                    Director.Enable(true);
                }
            }
            drawnFrame = null;
            labelFrame = null;
        }

        public bool ApplyCameraPreset(string preset, float holdSeconds = 10f)
        {
            if (Mini || world3D == null) return false;
            float targetZoom;
            Vector2 targetTile;
            switch ((preset ?? "").Trim().ToLowerInvariant())
            {
                case "corridor": targetZoom = 2.05f; targetTile = new Vector2(48f, 48f); break;
                case "center": targetZoom = 3.15f; targetTile = new Vector2(48f, 48f); break;
                case "west": targetZoom = 2.85f; targetTile = new Vector2(37.5f, 48f); break;
                case "east": targetZoom = 2.85f; targetTile = new Vector2(58.5f, 48f); break;
                case "red-hq": targetZoom = 3.05f; targetTile = new Vector2(9.5f, 9.5f); break;
                case "blue-hq": targetZoom = 3.05f; targetTile = new Vector2(86.5f, 86.5f); break;
                case "hub": targetZoom = 3.20f; targetTile = new Vector2(48f, 48f); break;
                case "board": targetZoom = 1.00f; targetTile = new Vector2(48f, 48f); break;
                default: return false;
            }
            return ApplyCameraView(targetZoom, targetTile.x, targetTile.y, holdSeconds);
        }

        private void SyncSourceIfNeeded()
        {
            if (controller == null || controller.Playback.Frames.Count == 0 || sourceVersion == controller.SourceVersion)
                return;
            foreach (var pair in units)
                Release(pair.Value.gameObject);
            units.Clear();
            foreach (var line in links)
                Release(line.gameObject);
            links.Clear();
            Selected = -1;
            FollowEvents = false;
            eventTick = -1;
            pulseTick = -1;
            ResetView();
            drawnFrame = null;
            sourceVersion = controller.SourceVersion;
        }

        public bool ApplyCameraView(float targetZoom, float tileX, float tileY, float holdSeconds = 8f)
        {
            if (Mini || world3D == null || !float.IsFinite(targetZoom + tileX + tileY + holdSeconds)) return false;
            SyncSourceIfNeeded();
            Follow = FollowEvents = false;
            Director.HoldManual(Time.realtimeSinceStartup, holdSeconds);
            zoom = Mathf.Clamp(targetZoom, .5f, 4f);
            world3D.SyncRotation(zoom);
            Vector2 center = world3D.BoardCenter;
            if (center == Vector2.zero && controller != null && controller.Playback.Frames.Count > 0)
            {
                var f = controller.Frame;
                bool duel = f.rulesVersion != null && f.rulesVersion.Contains(RelayDuelDefinition.FeatureSet);
                center = ObserverValley.FrameArea(f.width, f.height, f.terrain, duel).center;
            }
            pan = new Vector2(Mathf.Clamp(tileX, 0f, 96f), Mathf.Clamp(tileY, 0f, 96f)) - center;
            drawnFrame = null;
            return true;
        }

        internal void SelectQuality(bool finals)
        {
            Quality.Select(finals);
            drawnFrame = null;
        }

        private void TakeOver()
        {
            Follow = FollowEvents = false;
            Director.Interrupt(Time.realtimeSinceStartup);
        }
        public bool Mini;
        public bool MotionEnabled = true;
        public bool Diorama = true, Labels = true;
        private bool drawnMotion, drawnPlaying;
        private ObserverFrame labelFrame;
        private readonly HashSet<int> visibleIds = new HashSet<int>();
        private int labelSelection = -1, labelSide = -2;
        private bool labelZoom, labelEnabled;
        private int drawnSeek = -1;
        private float drawnZoom;
        public ObserverMap MainMap;
        private int eventTick = -1;
        private Font font;
        private readonly Sprite[] sprites = new Sprite[5];
        private int sourceVersion = -1;
        private static readonly string[] KindLabels = { "C", "E", "T", "M", "S" };

        public void Initialize(ObserverController source, Font labelFont)
        {
            controller = source;
            font = labelFont;
            viewport = (RectTransform)transform;
            string[] names = { "police", "crime", "student", "book", "wall1" };
            for (int i = 0; i < names.Length; i++)
                sprites[i] = Resources.Load<Sprite>("LegacySprites/" + names[i]);
            world = NewRect("World", viewport);
            world.anchorMin = world.anchorMax = world.pivot = new Vector2(.5f, .5f);
            ground = NewRect("Terrain", world).gameObject.AddComponent<RawImage>();
            ground.raycastTarget = false;
            if (!Mini)
            {
                world3D = gameObject.AddComponent<ObserverWorld3D>();
                world3D.Initialize();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                SelectQuality(Array.IndexOf(Environment.GetCommandLineArgs(), "-finals") >= 0);
#endif
            }
            rangeRing = NewRect("Selected vision", world);
            rangeRing.anchorMin = rangeRing.anchorMax = rangeRing.pivot = new Vector2(.5f, .5f);
            var ring = rangeRing.gameObject.AddComponent<ObserverRangeRing>();
            ring.raycastTarget = false;
            ring.color = new Color(.9f, .85f, .4f, .8f);
            rangeRing.gameObject.SetActive(false);
            if (!Mini)
            {
                var pulse = NewRect("Battlefield event pulse", world);
                pulse.anchorMin = pulse.anchorMax = pulse.pivot = new Vector2(.5f, .5f);
                eventPulse = pulse.gameObject.AddComponent<ObserverRangeRing>();
                eventPulse.raycastTarget = false;
                eventPulse.enabled = false;
            }
        }
        private static RectTransform NewRect(string name, Transform parent)
        {
            var result = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            result.SetParent(parent, false);
            return result;
        }
        private void LateUpdate()
        {
            if (controller == null || controller.Playback.Frames.Count == 0)
                return;
            SyncSourceIfNeeded();
            var frame = controller.Frame;
            float baseScale = Math.Min(viewport.rect.width / frame.width, viewport.rect.height / frame.height);
            if (baseScale <= 0) return;
            if (FollowEvents && frame.tick != eventTick && VisibleEventEntity(frame, frame.eventFocusId, controller.Side) != null)
            {
                Selected = frame.eventFocusId;
                Follow = true;
                eventTick = frame.tick;
            }
            if (world3D != null)
            {
                var canvas = ground.canvas.rootCanvas;
                Vector2 pixels = viewport.rect.size * canvas.scaleFactor;
                if (canvas.renderMode != RenderMode.WorldSpace)
                {
                    // The root canvas maps its logical rect onto the physical drawing buffer.
                    Vector2 logical = ((RectTransform)canvas.transform).rect.size;
                    if (logical.x <= 0 || logical.y <= 0) return;
                    Vector2 buffer = canvas.pixelRect.size;
                    pixels = Vector2.Scale(viewport.rect.size, new Vector2(buffer.x / logical.x, buffer.y / logical.y));
                }
                int next = controller.Playback.Index + 1;
                ObserverFrame following = !controller.IsLive && next < controller.Playback.Frames.Count ? controller.Playback.Frames[next] : null;
                float fraction = controller.IsLive ? 0 : controller.Playback.Fraction;
                bool hold = controller.IsLive && controller.Hold;
                bool live = controller.IsLive && !hold && (controller.LiveBuffer.Status == "running" || controller.LiveBuffer.Status == "frame received");
                float now = Time.realtimeSinceStartup;
                if (frame != drawnFrame) animateUntil = now + .55f;
                bool sceneChanged = frame != drawnFrame || following != drawnNext || controller.Side != drawnSide || fraction != drawnFraction ||
                    hold != drawnHold || live != drawnLive || (live && now <= animateUntil);
                bool playing = controller.IsLive ? live : controller.Playback.Playing;
                int seek = controller.Playback.SeekVersion;
                Director.Sample(frame, controller.Side, sourceVersion, seek, now, playing, MotionEnabled,
                    Follow || FollowEvents, ref zoom, ref pan);
                // Strictly update dynamic zoom rotation first so FocusOffset, DrawField, and Project share identical matrices.
                bool rotationChanged = world3D.SyncRotation(zoom);
#if UNITY_WEBGL && !UNITY_EDITOR
                sceneChanged |= Quality.Measure(Time.unscaledDeltaTime, playing && Application.isFocused);
#endif
                bool viewportChanged = world3D.SetViewport(viewport.rect.size, pixels);
                sceneChanged |= rotationChanged || world3D.UsingField != Diorama || (Diorama && (drawnMotion != MotionEnabled ||
                    drawnPlaying != playing || drawnSeek != seek || drawnZoom != zoom));
                if (sceneChanged)
                {
                    if (Diorama)
                        world3D.DrawField(frame, following, controller.Side, fraction, controller.SourceVersion, zoom,
                            controller.IsLive ? null : controller.Playback, MotionEnabled, playing, live, hold, seek);
                    else world3D.UpdateScene(frame, following, controller.Side, fraction, controller.SourceVersion, live, hold);
                    drawnMotion = MotionEnabled;
                    drawnPlaying = playing;
                    drawnSeek = seek;
                    drawnZoom = zoom;
                    drawnFrame = frame;
                    drawnNext = following;
                    drawnSide = controller.Side;
                    drawnFraction = fraction;
                    drawnHold = hold;
                    drawnLive = live;
                }
                if (Follow)
                {
                    var target = VisibleEventEntity(frame, Selected, controller.Side);
                    if (target != null) pan = world3D.FocusOffset(target);
                }
                bool cameraChanged = world3D.SetCamera(zoom, pan);
                if (sceneChanged || cameraChanged || viewportChanged) world3D.RenderCamera();
                ground.texture = world3D.Image;
#if UNITY_WEBGL && !UNITY_EDITOR
                SendRadar(frame, now);
#endif
            }
            int maskedSide = frame.staticTerrainKnown ? -1 : controller.Side;
            int[] visibility = maskedSide < 0 ? null : frame.visibleToMask;
            if (world3D == null && (terrainTexture == null || terrainTexture.width != frame.width || terrainTexture.height != frame.height ||
                terrainCells != frame.terrain || terrainVisibility != visibility || terrainSide != maskedSide))
            {
                if (terrainTexture == null || terrainTexture.width != frame.width || terrainTexture.height != frame.height)
                {
                    if (terrainTexture != null) Release(terrainTexture);
                    terrainTexture = new Texture2D(frame.width, frame.height, TextureFormat.RGBA32, false);
                    terrainTexture.filterMode = FilterMode.Point;
                    ground.texture = terrainTexture;
                }
                Color[] palette = { new Color(.16f, .29f, .24f), new Color(.55f, .52f, .39f), new Color(.16f, .38f, .55f), new Color(.37f, .4f, .39f) };
                var pixels = new Color[frame.terrain.Length];
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = visibility != null && (visibility[i] & (1 << maskedSide)) == 0 ? new Color(.05f, .08f, .11f) : palette[frame.terrain[i]];
                terrainTexture.SetPixels(pixels);
                terrainTexture.Apply();
                terrainCells = frame.terrain;
                terrainVisibility = visibility;
                terrainSide = maskedSide;
            }
            float scale = world3D != null ? 1 : baseScale * (Mini ? 1 : zoom);
            if (world3D == null && Follow && !Mini)
                foreach (var entity in frame.entities)
                if (entity.id == Selected && frame.Visible(entity, controller.Side))
                    pan = -Position(entity, frame) * scale;
            world.anchoredPosition = Mini || world3D != null ? Vector2.zero : pan;
            ground.rectTransform.anchorMin = ground.rectTransform.anchorMax = ground.rectTransform.pivot = new Vector2(.5f, .5f);
            ground.rectTransform.sizeDelta = world3D != null ? viewport.rect.size : new Vector2(frame.width, frame.height) * scale;
            DrawEventPulse(frame, scale);
            rangeRing.gameObject.SetActive(false);
            foreach (var entity in frame.entities)
                if (!Mini && entity.id == Selected && entity.kind <= 2 && frame.Visible(entity, controller.Side))
                {
                    int radius = entity.kind == 0 ? 5 : entity.kind == 1 ? 4 : 3;
                    rangeRing.gameObject.SetActive(true);
                    rangeRing.anchoredPosition = (world3D == null ? Position(entity, frame) : world3D.Project(entity, .2f)) * scale;
                    rangeRing.sizeDelta = world3D == null ? Vector2.one * radius * 2 * scale :
                        new Vector2(1, world3D.GroundForeshortening) * (radius * 2 * world3D.ProjectedUnitScale);
                }
            bool sceneLabelsChanged = labelSelection != Selected || labelZoom != (zoom >= 1.8f) ||
                labelEnabled != Labels || labelSide != controller.Side;
            if (labelFrame != frame || labelSide != controller.Side)
            {
                visibleIds.Clear();
                foreach (var entity in frame.entities)
                    if (frame.Visible(entity, controller.Side)) visibleIds.Add(entity.id);
                foreach (var pair in units)
                    if (!visibleIds.Contains(pair.Key) && pair.Value.gameObject.activeSelf) pair.Value.gameObject.SetActive(false);
            }
            foreach (var entity in frame.entities)
            {
                if (!frame.Visible(entity, controller.Side))
                    continue;
                RectTransform view;
                if (!units.TryGetValue(entity.id, out view))
                {
                    view = NewRect("Entity " + entity.id, world);
                    view.anchorMin = view.anchorMax = view.pivot = new Vector2(.5f, .5f);
                    view.gameObject.AddComponent<Image>().raycastTarget = false;
                    var icon = NewRect("Icon", view);
                    icon.anchorMin = Vector2.zero;
                    icon.anchorMax = Vector2.one;
                    icon.offsetMin = Vector2.one * 2;
                    icon.offsetMax = -Vector2.one * 2;
                    var image = icon.gameObject.AddComponent<Image>();
                    image.raycastTarget = false;
                    image.preserveAspect = true;
                    var label = NewRect("Label", view);
                    label.anchorMin = label.anchorMax = new Vector2(.5f, 0);
                    label.pivot = new Vector2(.5f, 1);
                    label.sizeDelta = new Vector2(100, 22);
                    var text = label.gameObject.AddComponent<Text>();
                    text.font = font;
                    text.fontSize = 11;
                    text.alignment = TextAnchor.UpperCenter;
                    text.raycastTarget = false;
                    units.Add(entity.id, view);
                }
                var currentIcon = view.GetChild(0).GetComponent<Image>();
                currentIcon.sprite = sprites[Mathf.Clamp(entity.kind, 0, 4)];
                currentIcon.enabled = world3D == null && currentIcon.sprite != null;
                if (!view.gameObject.activeSelf) view.gameObject.SetActive(true);
                view.anchoredPosition = Position(entity, frame) * scale;
                view.sizeDelta = Vector2.one * (Mini ? 5 : Math.Max(18, (world3D != null ? world3D.ProjectedUnitScale : scale) * 2.7f));
                view.GetComponent<Image>().color = world3D != null ? Color.clear : entity.side < 0 ? new Color(.7f, .72f, .65f) : entity.side == 0 ? new Color(.88f, .4f, .35f) : new Color(.36f, .7f, .91f);
                var labelText = view.GetComponentInChildren<Text>();
                if (StageMode && world3D != null)
                {
                    string stageStatus = StageStatusCaption(entity);
                    bool showStageLabel = Labels && !Mini && (entity.id == Selected ||
                        (entity.zoneWidth > 0 && zoom >= 1.6f) ||
                        (stageStatus != null && zoom >= 2.4f));
                    labelText.enabled = showStageLabel;
                    if (showStageLabel)
                    {
                        labelText.color = new Color32(36, 31, 24, 255);
                        string prefix = entity.side < 0 ? "" : entity.side == 0 ? "红·" : "蓝·";
                        string body = stageStatus != null ? stageStatus :
                            (string.IsNullOrEmpty(entity.shortLabel) ? KindLabels[entity.kind] : entity.shortLabel);
                        string desired = prefix + body;
                        if (labelText.text != desired) labelText.text = desired;
                    }
                }
                else
                {
                    labelText.enabled = Labels && !Mini && (world3D == null || zoom >= 1.8f || entity.id == Selected || entity.zoneWidth > 0);
                    if (labelText.enabled) labelText.color = Diorama && world3D != null ? new Color32(42, 37, 29, 255) : Color.white;
                    if (labelText.enabled && (sceneLabelsChanged || !ReferenceEquals(labelFrame, frame)))
                        labelText.text = (entity.side < 0 ? "" : entity.side == 0 ? "红·" : "蓝·") +
                        (string.IsNullOrEmpty(entity.shortLabel) ? KindLabels[entity.kind] : entity.shortLabel) +
                        (entity.suppressed ? " [受压制]" : "");
                }
            }
            labelFrame = frame;
            labelSelection = Selected;
            labelZoom = zoom >= 1.8f;
            labelSide = controller.Side;
            labelEnabled = Labels;
            if (world3D != null) return;
            while (links.Count < frame.links.Length)
            {
                var line = NewRect("Link", world);
                line.anchorMin = line.anchorMax = line.pivot = new Vector2(.5f, .5f);
                line.gameObject.AddComponent<Image>().raycastTarget = false;
                line.SetSiblingIndex(1);
                links.Add(line);
            }
            for (int i = 0; i < links.Count; i++)
            {
                var line = links[i];
                line.gameObject.SetActive(false);
                if (i >= frame.links.Length)
                    continue;
                var link = frame.links[i];
                var from = VisibleEventEntity(frame, link.from, controller.Side);
                var to = VisibleEventEntity(frame, link.to, controller.Side);
                if (from == null || to == null || !frame.Visible(from, controller.Side) || !frame.Visible(to, controller.Side))
                    continue;
                Vector2 a = Position(from, frame) * scale, b = Position(to, frame) * scale;
                line.gameObject.SetActive(true);
                line.anchoredPosition = (a + b) / 2;
                line.sizeDelta = new Vector2((b - a).magnitude, Mini ? 1 : 2);
                line.localEulerAngles = new Vector3(0, 0, Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg);
                line.GetComponent<Image>().color = link.connected ? new Color(.45f, .85f, .69f) : Color.gray;
            }
        }

        private void DrawEventPulse(ObserverFrame frame, float scale)
        {
            if (eventPulse == null) return;
            int side = controller.Side;
            int seek = controller.Playback.SeekVersion;
            bool playing = controller.IsLive ? !controller.Hold : controller.Playback.Playing;
            bool continuous = pulseTick >= 0 && frame.tick >= pulseTick && side == pulseSide && seek == pulseSeek;
            float now = Time.realtimeSinceStartup;
            if (!MotionEnabled || !playing || !continuous || (world3D != null && world3D.UsingField && world3D.Field.signals.Priority > 1))
                pulseTarget = -1;
            else if (frame.tick > pulseTick)
            {
                // Catch events between two rendered frames at higher replay speeds.
                int framesToCheck = controller.IsLive ? 1 : Mathf.Min(frame.tick - pulseTick, 8);
                for (int offset = 0; offset < framesToCheck; offset++)
                {
                    var recent = offset == 0 ? frame : controller.Playback.Frames[controller.Playback.Index - offset];
                    if (VisibleEventEntity(recent, recent.eventFocusId, side) == null ||
                        VisibleEventEntity(frame, recent.eventFocusId, side) == null) continue;
                    pulseTarget = recent.eventFocusId;
                    pulseStart = now;
                    break;
                }
            }
            pulseTick = frame.tick;
            pulseSide = side;
            pulseSeek = seek;

            float progress = (now - pulseStart) / PulseSeconds;
            var entity = progress < 1 ? VisibleEventEntity(frame, pulseTarget, side) : null;
            if (entity == null)
            {
                pulseTarget = -1;
                eventPulse.enabled = false;
                return;
            }
            var rect = eventPulse.rectTransform;
            rect.anchoredPosition = (world3D == null ? Position(entity, frame) : world3D.Project(entity, .2f)) * scale;
            float diameter = Mathf.Lerp(25, 66, 1 - (1 - progress) * (1 - progress));
            rect.sizeDelta = Vector2.one * diameter;
            var tint = PulseColors[entity.side < 0 ? 2 : entity.side];
            tint.a = .95f * (1 - progress);
            eventPulse.color = tint;
            eventPulse.enabled = true;
        }

        private static ObserverEntity VisibleEventEntity(ObserverFrame frame, int id, int side)
        {
            if (id < 0) return null;
            foreach (var entity in frame.entities)
                if (entity.id == id && frame.Visible(entity, side)) return entity;
            return null;
        }

        private Vector2 Position(ObserverEntity entity, ObserverFrame frame)
        {
            if (world3D != null) return world3D.Project(entity, entity.kind <= 2 ? 1.6f : 0);
            if (Mini && MainMap != null && MainMap.drawnFrame == frame && MainMap.drawnSide == controller.Side &&
                MainMap.world3D != null && MainMap.world3D.UsingField)
            {
                var p = MainMap.world3D.Field.Position(entity);
                return new Vector2(p.x - frame.width / 2f, p.z - frame.height / 2f);
            }
            return new Vector2(entity.x + .5f - frame.width / 2f, entity.y + .5f - frame.height / 2f);
        }
        public void ResetCamera()
        {
            TakeOver();
            ResetView();
        }
        private void ResetView()
        {
            zoom = controller != null && controller.Playback.Frames.Count > 0 &&
                controller.Frame.rulesVersion.Contains(RelayDuelDefinition.FeatureSet) && world3D == null ? 2.4f : 1f;
            pan = Vector2.zero;
            Follow = false;
        }
        private static void Release(UnityEngine.Object value)
        {
            var gameObject = value as GameObject;
            if (gameObject != null)
                gameObject.SetActive(false);
            if (Application.isPlaying)
                Destroy(value);
            else
                DestroyImmediate(value);
        }
        public void OnScroll(PointerEventData e)
        {
            if (Mini) return;
            Director.Interrupt(Time.realtimeSinceStartup);
            FollowEvents = false;
            float next = Mathf.Clamp(zoom * (1 + e.scrollDelta.y * .12f), .5f, 4);
            if (next == zoom) return;
            if (world3D != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, e.position,
                e.enterEventCamera ?? e.pressEventCamera, out var point) && viewport.rect.Contains(point))
            {
                Vector2 cursor = point - viewport.rect.center;
                if (cursor.sqrMagnitude > .0001f)
                {
                    // Manual zoom takes over from follow when the pointer is off center.
                    Follow = false;
                    pan += world3D.GroundDelta(cursor, zoom) - world3D.GroundDelta(cursor, next);
                }
            }
            zoom = next;
        }
        public void OnDrag(PointerEventData e)
        {
            if (Mini)
                return;
            TakeOver();
            Vector2 local, previous;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, e.position, e.pressEventCamera, out local);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, e.position - e.delta, e.pressEventCamera, out previous);
            pan += world3D != null ? -world3D.GroundDelta(local - previous, zoom) : local - previous;
        }
        public void OnPointerClick(PointerEventData e)
        {
            if (!Mini) TakeOver();
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, e.position, e.pressEventCamera, out local);
            local -= viewport.rect.center;
            if (Mini && MainMap != null)
            {
                MainMap.TakeOver();
                if (MainMap.world3D == null)
                    MainMap.pan = -local * MainMap.zoom * Math.Min(MainMap.viewport.rect.width / controller.Frame.width, MainMap.viewport.rect.height / controller.Frame.height) / Math.Min(viewport.rect.width / controller.Frame.width, viewport.rect.height / controller.Frame.height);
                else
                {
                    float miniScale = Math.Min(viewport.rect.width / controller.Frame.width, viewport.rect.height / controller.Frame.height);
                    MainMap.pan = local / miniScale + new Vector2(controller.Frame.width, controller.Frame.height) * .5f -
                        MainMap.world3D.BoardCenter;
                }
                return;
            }
            float nearest = 24;
            Selected = -1;
            foreach (var pair in units)
                if (pair.Value.gameObject.activeSelf)
                {
                    float distance = (pair.Value.anchoredPosition + world.anchoredPosition - local).magnitude;
                    if (distance < nearest)
                    {
                        nearest = distance;
                        Selected = pair.Key;
                    }
                }
        }
        private static string StageStatusCaption(ObserverEntity e)
        {
            // Strictly drawn from the 721-glyph static subset of RelayObserverSC.ttf (zero missing WebGL glyphs).
            if (e.suppressed) return "[受压制]";
            if (e.kind > 2) return null;
            if (e.activity == "decode") return "正在译电";
            if (e.activity == "buildBridge") return "正在建桥";
            if (e.activity == "setupStation") return "正在架台";
            if (e.activity == "buildRelay") return "正在建中继";
            if (e.activity == "deliverMaterials") return "向枢纽交付器材";
            return null;
        }

        internal string BuildRadarPayload(ObserverFrame frame, int perspectiveSide, System.Text.StringBuilder sb)
        {
            var image = world3D != null ? world3D.Image : null;
            int rtW = image != null ? image.width : 0;
            int rtH = image != null ? image.height : 0;
            int aa = image != null ? image.antiAliasing : 1;
            int pitch10 = world3D != null ? Mathf.RoundToInt(world3D.CurrentPitch * 10f) : 550;
            int speed100 = controller != null ? Mathf.RoundToInt(controller.Playback.Speed * 100f) : 100;
            sb.Clear().Append(frame.width).Append(',').Append(frame.height).Append(',')
                .Append(frame.scoreHalfPoints[0]).Append(',').Append(frame.scoreHalfPoints[1]).Append(',')
                .Append(rtW).Append(',').Append(rtH).Append(',').Append(aa)
                .Append(',').Append(world3D != null ? Quality.Step : 0).Append(',').Append(world3D != null && Quality.Finals ? 1 : 0)
                .Append(',').Append(world3D != null && world3D.UsingField && world3D.Field.Low ? 1 : 0).Append(',').Append(Director.Enabled ? 1 : 0)
                .Append(',').Append(Mathf.RoundToInt(zoom * 100f))
                .Append(',').Append(Mathf.RoundToInt(pan.x * 100f))
                .Append(',').Append(Mathf.RoundToInt(pan.y * 100f))
                .Append(',').Append(pitch10)
                .Append(',').Append((int)Director.Current)
                .Append(',').Append(StageMode ? 1 : 0)
                .Append(',').Append(speed100);
            foreach (var e in frame.entities)
                if (e.kind < 3 && frame.Visible(e, perspectiveSide))
                    sb.Append('|').Append(e.side).Append(',').Append(e.kind).Append(',')
                        .Append(Mathf.RoundToInt((e.x + .5f) * 100)).Append(',').Append(Mathf.RoundToInt((e.y + .5f) * 100));
            return sb.ToString();
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // Local display fallback only. Never include hidden units, network addresses, or future data.
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void RelayObserverMessage(string state, int tick, int durationTicks, int frames, int playing, string message);
        private int radarSide = -2, radarSource = -1;
        private float radarNext;
        private readonly System.Text.StringBuilder radar = new System.Text.StringBuilder(512);
        private void SendRadar(ObserverFrame frame, float now)
        {
            if (radarSide == controller.Side && radarSource == sourceVersion && now < radarNext) return;
            radarNext = now + .25f;
            radarSide = controller.Side;
            radarSource = sourceVersion;
            RelayObserverMessage("radar", frame.tick, frame.durationTicks, controller.Playback.Frames.Count, 0,
                BuildRadarPayload(frame, radarSide, radar));
        }
#endif
        private void OnDestroy()
        {
            if (terrainTexture != null)
                Release(terrainTexture);
        }
    }
}
