using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TuringSignalRelay
{
    public sealed class ObserverHud : MonoBehaviour
    {
        private static readonly Color Backdrop = new Color32(10, 20, 31, 255);
        private static readonly Color Panel = new Color32(17, 34, 48, 255);
        private static readonly Color Raised = new Color32(28, 52, 67, 255);
        private static readonly Color Edge = new Color32(49, 79, 94, 255);
        private static readonly Color Ink = new Color32(228, 241, 244, 255);
        private static readonly Color Muted = new Color32(155, 181, 192, 255);
        private static readonly Color Signal = new Color32(130, 226, 203, 255);
        private static readonly Color Red = new Color32(255, 147, 126, 255);
        private static readonly Color Blue = new Color32(113, 212, 247, 255);
        private static readonly float[] Speeds = { 1f, 1.5f, 2f, 3f };
        private const string MotionPreference = "relay-observer-motion";

        private ObserverController controller;
        private ObserverMap map;
        private System.Action refreshModes;
        private CanvasScaler scaler;
        private Canvas canvas;
        private float textScale;
        private Vector2 lastCanvasSize;
        private ObserverGraph graph;
        private Font font, figures;
        private Text source, motionLabel, clock, phase, playing, elapsed, recent, notice;
        private Text conditions, selection, eventLogText, connectLabel;
        private InputField path, url, token;
        private Slider timeline;
        private Button step, followUnit, followEvent;
        private readonly Text[] scores = new Text[2], gains = new Text[2];
        private readonly Text[] teamScores = new Text[2], teamRosters = new Text[2];
        private readonly Image[] scoreCards = new Image[2];
        private readonly int[] deltas = new int[2];
        private readonly Button[] perspective = new Button[3], speedButtons = new Button[4], chapters = new Button[5], tabs = new Button[3];
        private readonly RectTransform[] markers = new RectTransform[5], sections = new RectTransform[3];
        private readonly int[] chapterTicks = { 0, -1, 1750, 5350, 0 };
        private readonly ObserverEventLog eventLog = new ObserverEventLog(8);
        private ScrollRect sidebarScroll;
        private ObserverFrame displayedFrame;
        private int sourceVersion = -1, seekVersion = -1, displayedSide = -2;
        private float displayedSpeed;
        private int displayedChapter = -1, timelineIndex;
        private int[] scoreAtOrBefore = Array.Empty<int>();
        private string lastScore = "";
        private bool motionEnabled;
        private float scoreSignalTime;
        private Color recentPulseColor;
        private Image recentSignal;
        private Image rootBackdrop, mapBackdrop;
        private readonly System.Collections.Generic.List<GameObject> chrome = new System.Collections.Generic.List<GameObject>(16);
        private bool stageMode;
        public bool StageMode => stageMode;

        public void SetStageMode(bool enabled)
        {
            if (stageMode == enabled) return;
            stageMode = enabled;
            for (int i = 0; i < chrome.Count; i++)
                if (chrome[i] != null) chrome[i].SetActive(!stageMode);
            if (rootBackdrop != null) rootBackdrop.color = stageMode ? BenchMesh.C(0xe6dfd3) : Backdrop;
            if (mapBackdrop != null) mapBackdrop.color = stageMode ? BenchMesh.C(0xe6dfd3) : Panel;
            if (map != null)
            {
                map.SetStageMode(stageMode);
                var board = (RectTransform)map.transform;
                if (stageMode) board.offsetMin = board.offsetMax = Vector2.zero;
            }
            lastCanvasSize = Vector2.zero;
            refreshModes?.Invoke();
        }

        public void Initialize(ObserverController sourceController)
        {
            controller = sourceController;
            motionEnabled = PlayerPrefs.GetInt(MotionPreference, 1) != 0;
#if UNITY_WEBGL && !UNITY_EDITOR
            font = Resources.Load<Font>("ObserverFonts/RelayObserverSC");
            figures = font;
#else
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Arial" }, 16);
            figures = Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Segoe UI", "Arial" }, 16);
#endif
            var canvasObject = new GameObject("ObserverCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 800);
            scaler.matchWidthOrHeight = 0;
            var root = (RectTransform)canvasObject.transform;
            rootBackdrop = Surface(root, Backdrop);
            if (FindFirstObjectByType<EventSystem>() == null)
                new GameObject("ObserverInput", typeof(EventSystem), typeof(StandaloneInputModule)).transform.SetParent(transform, false);

            BuildHeader(root);
            BuildBattlefield(root);
            BuildSidebar(root);
            BuildTransport(root);
            Update();
        }

        private void BuildHeader(RectTransform root)
        {
            var band = Rect(root, "Match header", 0, 0, 1280, 76);
            chrome.Add(band.gameObject);
            Horizontal(band, 0, 0);
            Surface(band, Panel);
            Horizontal(Surface(Rect(band, "Header rule", 0, 75, 1, 1), Edge).rectTransform, 0, 0);
            Surface(Rect(band, "Signal color", 16, 17, 3, 42), Signal);
            Label(band, "电波接力", 29, 10, 205, 33, 27, Ink).fontStyle = FontStyle.Bold;
            Label(band, "对局观战", 30, 45, 188, 20, 13, Muted);

            var center = Rect(band, "Scoreboard", 0, 9, 420, 57);
            center.anchorMin = center.anchorMax = new Vector2(.5f, 1);
            center.pivot = new Vector2(.5f, 1);
            center.anchoredPosition = new Vector2(0, -9);
            for (int side = 0; side < 2; side++)
            {
                Color teamColor = side == 0 ? Red : Blue;
                var team = Rect(center, side == 0 ? "Red score" : "Blue score", side == 0 ? 0 : 276, 0, 144, 57);
                scoreCards[side] = Surface(team, Raised);
                Surface(Rect(team, "Team color", 0, 0, 144, 2), teamColor);
                Label(team, side == 0 ? "红方" : "蓝方", 10, 10, 41, 20, 14, teamColor).fontStyle = FontStyle.Bold;
                scores[side] = Label(team, "0", 50, 5, 84, 44, 32, Ink, TextAnchor.MiddleRight);
                scores[side].font = figures;
                gains[side] = Label(team, "", 10, 32, 62, 18, 13, teamColor);
                gains[side].font = figures;
            }
            clock = Label(center, "15:00", 144, 0, 132, 39, 26, Ink, TextAnchor.MiddleCenter);
            clock.font = figures;
            Label(center, "比赛剩余", 144, 38, 132, 18, 12, Muted, TextAnchor.MiddleCenter);

            var right = Rect(band, "Source and motion", 0, 16, 201, 46);
            Right(right, 16);
            source = Label(right, "", 0, 0, 107, 44, 13, Signal, TextAnchor.MiddleRight);
            motionLabel = Button(right, "Motion", "动效", 114, 6, 87, 32, ToggleMotion).GetComponentInChildren<Text>();

            var viewLabel = Label(root, "视角", 16, 87, 49, 34, 13, Muted);
            chrome.Add(viewLabel.gameObject);
            perspective[0] = Button(root, "All", "全图", 64, 87, 66, 34, () => controller.SelectSide(-1));
            perspective[1] = Button(root, "Red view", "红方视角", 136, 87, 89, 34, () => controller.SelectSide(0));
            perspective[2] = Button(root, "Blue view", "蓝方视角", 231, 87, 89, 34, () => controller.SelectSide(1));
            var resetBtn = Button(root, "Reset camera", "重置镜头", 332, 87, 89, 34, () => map.ResetCamera());
            phase = Label(root, "", 440, 87, 780, 34, 14, Muted, TextAnchor.MiddleRight);
            chrome.Add(perspective[0].gameObject);
            chrome.Add(perspective[1].gameObject);
            chrome.Add(perspective[2].gameObject);
            chrome.Add(resetBtn.gameObject);
            chrome.Add(phase.gameObject);
#if UNITY_WEBGL && !UNITY_EDITOR
            Horizontal(phase.rectTransform, 446, 16);
#else
            Horizontal(phase.rectTransform, 644, 16);
            var quality = Button(root, "Quality", "普通浏览", 428, 87, 102, 34, () => map.SelectQuality(!map.Quality.Finals));
            var director = Button(root, "Director", "导播关", 537, 87, 94, 34, () => map.Director.Enable(!map.Director.Enabled));
            chrome.Add(quality.gameObject);
            chrome.Add(director.gameObject);
            void RefreshModes()
            {
                SetText(quality.GetComponentInChildren<Text>(), map.Quality.Finals ? "决赛演播" : "普通浏览");
                SetText(director.GetComponentInChildren<Text>(), map.Director.Enabled ? "导播开" : "导播关");
                SurfaceColor(quality, map.Quality.Finals, Signal);
                SurfaceColor(director, map.Director.Enabled, Signal);
            }
            quality.onClick.AddListener(RefreshModes);
            director.onClick.AddListener(RefreshModes);
            refreshModes = RefreshModes;
#endif
        }

        private void BuildBattlefield(RectTransform root)
        {
            var mapArea = Rect(root, "Map", 16, 132, 900, 500);
            mapArea.anchorMin = Vector2.zero;
            mapArea.anchorMax = Vector2.one;
            mapArea.offsetMin = new Vector2(16, 133);
            mapArea.offsetMax = new Vector2(-353, -132);
            mapBackdrop = Surface(mapArea, Panel, true);
            mapArea.gameObject.AddComponent<RectMask2D>();
            map = mapArea.gameObject.AddComponent<ObserverMap>();
            map.MotionEnabled = motionEnabled;
            map.Initialize(controller, font);
            refreshModes?.Invoke();
            // Keep the battlefield caption above the map without intercepting clicks.
            var legend = Rect(mapArea, "Battlefield legend", 9, 9, 282, 31);
            chrome.Add(legend.gameObject);
            Surface(legend, new Color32(10, 20, 31, 235));
            Label(legend, "战场", 9, 0, 49, 31, 15, Ink).fontStyle = FontStyle.Bold;
            Label(legend, "拖动平移  ·  滚轮缩放  ·  点击查看单位", 56, 0, 218, 31, 12, Muted);
            Text style = null, labels = null;
#if UNITY_WEBGL && !UNITY_EDITOR
            // The web font is a static subset. Use only glyphs available in that atlas.
            const string tableName = "对照 A", originalName = "对照 B";
#else
            const string tableName = "沙盘版", originalName = "旧模型";
#endif
            style = Button(mapArea, "Table style", tableName, 0, 9, 81, 31, () =>
            {
                map.Diorama = !map.Diorama;
                style.text = map.Diorama ? tableName : originalName;
            }).GetComponentInChildren<Text>();
            Right((RectTransform)style.transform.parent, 99);
            bool hasLegacy = map.GetComponent<ObserverWorld3D>().LegacyAvailable;
            style.transform.parent.gameObject.SetActive(hasLegacy);
            if (hasLegacy) chrome.Add(style.transform.parent.gameObject);
            labels = Button(mapArea, "Map labels", "标记开", 0, 9, 82, 31, () =>
            {
                map.Labels = !map.Labels;
                labels.text = map.Labels ? "标记开" : "标记关";
            }).GetComponentInChildren<Text>();
            Right((RectTransform)labels.transform.parent, 9);
            chrome.Add(labels.transform.parent.gameObject);
        }

        private void BuildSidebar(RectTransform root)
        {
            var sidebar = Rect(root, "Data panel", 0, 132, 324, 500);
            chrome.Add(sidebar.gameObject);
            sidebar.anchorMin = new Vector2(1, 0);
            sidebar.anchorMax = Vector2.one;
            sidebar.offsetMin = new Vector2(-340, 133);
            sidebar.offsetMax = new Vector2(-16, -132);
            Surface(sidebar, Panel);
            tabs[0] = Button(sidebar, "战况", "战况", 12, 10, 96, 33, () => ShowSection(0));
            tabs[1] = Button(sidebar, "双方分账", "双方分账", 114, 10, 96, 33, () => ShowSection(1));
            tabs[2] = Button(sidebar, "观战来源", "观战来源", 216, 10, 96, 33, () => ShowSection(2));
            Horizontal(Surface(Rect(sidebar, "Sidebar rule", 12, 50, 1, 1), Edge).rectTransform, 12, 12);
            var viewport = Rect(sidebar, "Viewport", 12, 56, 300, 400);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(12, 9);
            viewport.offsetMax = new Vector2(-12, -58);
            Surface(viewport, Panel, true);
            viewport.gameObject.AddComponent<RectMask2D>();
            sidebarScroll = sidebar.gameObject.AddComponent<ScrollRect>();
            sidebarScroll.viewport = viewport;
            sidebarScroll.horizontal = false;
            sidebarScroll.scrollSensitivity = 34;
            sidebarScroll.movementType = ScrollRect.MovementType.Clamped;
            for (int i = 0; i < sections.Length; i++)
            {
                sections[i] = Rect(viewport, tabs[i].name + "内容", 0, 0, 300, i == 1 ? 710 : i == 2 ? 380 : 601);
                Horizontal(sections[i], 0, 0);
            }

            var overview = sections[0];
            Label(overview, "比分走势", 0, 0, 120, 25, 15, Ink).fontStyle = FontStyle.Bold;
            Label(overview, "红方", 182, 0, 48, 25, 12, Red, TextAnchor.MiddleRight);
            Label(overview, "蓝方", 248, 0, 52, 25, 12, Blue, TextAnchor.MiddleRight);
            graph = Rect(overview, "Score history", 0, 31, 300, 74).gameObject.AddComponent<ObserverGraph>();
            graph.raycastTarget = false;
            conditions = Label(overview, "", 0, 110, 300, 26, 13, Muted);

            Label(overview, "战术小地图", 0, 141, 155, 25, 15, Ink).fontStyle = FontStyle.Bold;
            Label(overview, "点击定位", 209, 141, 91, 25, 12, Muted, TextAnchor.MiddleRight);
            var mini = Rect(overview, "Minimap", 0, 173, 300, 145);
            Surface(mini, Backdrop, true);
            mini.gameObject.AddComponent<RectMask2D>();
            var minimap = mini.gameObject.AddComponent<ObserverMap>();
            minimap.Mini = true;
            minimap.MainMap = map;
            minimap.Initialize(controller, font);
            followUnit = Button(overview, "Follow selected", "跟随单位", 0, 326, 146, 33, () => map.Follow = !map.Follow);
            followEvent = Button(overview, "Follow events", "跟随事件", 154, 326, 146, 33, () => map.FollowEvents = !map.FollowEvents);
            selection = Label(overview, "", 0, 370, 300, 52, 13, Muted, TextAnchor.UpperLeft);
            Label(overview, "事件记录", 0, 430, 300, 23, 15, Ink).fontStyle = FontStyle.Bold;
            eventLogText = Label(overview, "", 0, 462, 300, 132, 12, Muted, TextAnchor.UpperLeft);

            Label(sections[1], "任务与得分明细", 0, 0, 300, 30, 16, Ink).fontStyle = FontStyle.Bold;
            for (int side = 0; side < 2; side++)
            {
                string team = side == 0 ? "红方" : "蓝方";
                Color tint = side == 0 ? Red : Blue;
                var card = Rect(sections[1], team + "分账", 0, 41 + side * 128, 300, 118);
                Surface(card, Backdrop);
                Surface(Rect(card, "Team color", 0, 0, 2, 118), tint);
                Label(card, team + "分账", 10, 2, 280, 26, 14, tint).fontStyle = FontStyle.Bold;
                teamScores[side] = Label(card, "", 10, 32, 280, 81, 13, Ink, TextAnchor.UpperLeft);
                var roster = Rect(sections[1], team + "任务", 0, 306 + side * 195, 300, 188);
                Label(roster, team + "单位任务", 0, 0, 300, 27, 14, tint).fontStyle = FontStyle.Bold;
                teamRosters[side] = Label(roster, "", 0, 32, 300, 152, 13, Muted, TextAnchor.UpperLeft);
            }

            var settings = sections[2];
#if UNITY_WEBGL && !UNITY_EDITOR
            Label(settings, "网页比赛回放", 0, 0, 300, 27, 16, Ink).fontStyle = FontStyle.Bold;
            Label(settings, "请在比赛结果页切换场次和局次。\n使用下方时间轴定位，点击人物查看任务。", 0, 37, 300, 82, 14, Muted);
#else
            Label(settings, "本地回放", 0, 0, 300, 27, 16, Ink).fontStyle = FontStyle.Bold;
            Label(settings, "支持 .json 和 .jsonl", 0, 27, 300, 25, 13, Muted);
            path = Input(settings, "回放文件路径", 57, false);
            Button(settings, "Open replay", "打开回放", 0, 100, 300, 34, () => {
                controller.LoadReplay(path.text.Trim().Trim('"'));
                if (string.IsNullOrEmpty(controller.Error)) ShowSection(0);
            });
#endif
            Label(settings, "平台实时观战", 0, 160, 300, 30, 16, Ink).fontStyle = FontStyle.Bold;
            url = Input(settings, "观战快照地址", 202, false);
            token = Input(settings, "访问令牌", 247, true);
            url.onEndEdit.AddListener(_ => controller.ConnectionSettings(url.text, token.text));
            token.onEndEdit.AddListener(_ => controller.ConnectionSettings(url.text, token.text));
            connectLabel = Button(settings, "Connect", "连接观战", 0, 293, 300, 34, () => {
                controller.ConnectionSettings(url.text, token.text);
                controller.ToggleConnection();
                if (controller.IsLive) ShowSection(0);
            }).GetComponentInChildren<Text>();
            ShowSection(0);
        }

        private void BuildTransport(RectTransform root)
        {
            var dock = Rect(root, "Replay controls", 0, 0, 1280, 109);
            chrome.Add(dock.gameObject);
            dock.anchorMin = new Vector2(0, 0);
            dock.anchorMax = new Vector2(1, 0);
            dock.offsetMin = new Vector2(16, 14);
            dock.offsetMax = new Vector2(-16, 123);
            Surface(dock, Panel);
            Horizontal(Surface(Rect(dock, "Dock rule", 0, 0, 1, 1), Edge).rectTransform, 0, 0);
            recentSignal = Surface(Rect(dock, "Event accent", 11, 12, 3, 16), Signal);
            recent = Label(dock, "", 22, 5, 620, 30, 14, Ink);
            Horizontal(recent.rectTransform, 22, 335);
            notice = Label(dock, "", 0, 5, 316, 30, 12, Muted, TextAnchor.MiddleRight);
            Right(notice.rectTransform, 12);
            var timelineArea = Rect(dock, "Timeline", 12, 36, 900, 23);
            Horizontal(timelineArea, 15, 15);
            Surface(timelineArea, Color.clear, true);
            timeline = timelineArea.gameObject.AddComponent<Slider>();
            var rail = Surface(Rect(timeline.transform, "Rail", 0, 9, 900, 5), Edge);
            Horizontal(rail.rectTransform, 5, 5);
            var fill = Surface(Rect(rail.transform, "Progress", 0, 0, 1, 5), Signal);
            fill.rectTransform.offsetMin = fill.rectTransform.offsetMax = Vector2.zero;
            timeline.fillRect = fill.rectTransform;
            for (int i = 0; i < markers.Length; i++)
                markers[i] = Surface(Rect(rail.transform, "Chapter marker " + i, 0, -3, 2, 11), Muted).rectTransform;
            var handleTrack = Rect(timeline.transform, "Handle track", 0, 4, 900, 15);
            Horizontal(handleTrack, 5, 5);
            var handle = Surface(Rect(handleTrack, "Handle", 0, 0, 10, 0), Ink, true);
            handle.rectTransform.pivot = new Vector2(.5f, .5f);
            timeline.handleRect = handle.rectTransform;
            timeline.targetGraphic = handle;
            timeline.wholeNumbers = true;
            timeline.onValueChanged.AddListener(value => {
                int index = (int)value;
                if (!controller.IsLive && sourceVersion == controller.SourceVersion && index != timelineIndex)
                {
                    timelineIndex = index;
                    controller.Playback.Playing = false;
                    controller.Playback.Seek(index);
                }
            });

            playing = Button(dock, "Play", "播放", 12, 67, 83, 32, TogglePlayback).GetComponentInChildren<Text>();
            SurfaceColor(playing.transform.parent.GetComponent<Button>(), true, Signal);
            step = Button(dock, "Step +1", "单步", 101, 67, 55, 32, () => controller.Playback.Step());
            for (int i = 0; i < Speeds.Length; i++)
            {
                float speed = Speeds[i];
                string caption = speed.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "×";
                speedButtons[i] = Button(dock, caption, caption, 166 + i * 41, 67, 36, 32, () => controller.Playback.Speed = speed);
            }
            elapsed = Label(dock, "", 342, 67, 126, 32, 14, Muted);
            elapsed.font = figures;

            var navigation = Rect(dock, "Replay chapters", 0, 67, 424, 32);
            Right(navigation, 12);
            string[] captions = { "从头观看", "首次得分", "急报争夺", "枢纽冲刺", "终局分账" };
            for (int i = 0; i < captions.Length; i++)
            {
                int chapter = i;
                chapters[i] = Button(navigation, captions[i], captions[i], i * 85, 0, 84, 32,
                    () => { if (chapter == 4) ShowFinalScores(); else Jump(Math.Max(0, chapterTicks[chapter] - (chapter == 1 ? 20 : 0))); });
            }
        }

        private void Update()
        {
            if (controller == null || timeline == null || controller.Playback.Frames.Count == 0)
                return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!Application.isBatchMode && UnityEngine.Input.GetKeyDown(KeyCode.F2))
                SetStageMode(!stageMode);
#endif
            if (scaler.enabled)
            {
                var size = ((RectTransform)canvas.transform).rect.size;
                if (lastCanvasSize != size && size.x > 0)
                {
                    lastCanvasSize = size;
                    var board = (RectTransform)map.transform;
                    if (stageMode)
                    {
                        board.offsetMin = Vector2.zero;
                        board.offsetMax = Vector2.zero;
                    }
                    else
                    {
                        var panel = (RectTransform)sidebarScroll.transform;
                        bool portrait = size.y > size.x * 1.32f;
                        // A tall viewport can fit both a square map and a readable, scrollable data panel.
                        float panelScale = portrait ? (size.x - 32) / 324 : 1;
                        float panelHeight = portrait ? (size.y - 275) * .49f : size.y - 265;
                        panel.anchorMin = panel.anchorMax = new Vector2(1, 0);
                        panel.pivot = new Vector2(1, 0);
                        panel.anchoredPosition = new Vector2(-16, 133);
                        panel.sizeDelta = new Vector2(324, panelHeight / panelScale);
                        panel.localScale = Vector3.one * panelScale;
                        board.offsetMax = new Vector2(portrait ? -16 : -353, -132);
                        board.offsetMin = new Vector2(16, portrait ? 143 + panelHeight : 133);
                    }
                }
                // Keep the full toolbar on narrow buffers. Rebuild dynamic glyphs at the new pixel density.
                float referenceWidth = Mathf.Clamp(canvas.pixelRect.width, 960, 1280);
                scaler.referenceResolution = new Vector2(referenceWidth, 800);
                if (!stageMode && textScale != canvas.scaleFactor)
                {
                    textScale = canvas.scaleFactor;
                    foreach (var label in canvas.GetComponentsInChildren<Text>(true))
                    {
                        label.cachedTextGenerator.Invalidate();
                        label.SetVerticesDirty();
                    }
                }
            }
            else if (stageMode)
            {
                var board = (RectTransform)map.transform;
                board.offsetMin = Vector2.zero;
                board.offsetMax = Vector2.zero;
            }
            // Early return while chrome is hidden in StageMode to eliminate per-frame string formatting GC.
            if (stageMode) return;
            var frame = controller.Frame;
            bool changedSource = controller.SourceVersion != sourceVersion;
            bool seeked = controller.Playback.SeekVersion != seekVersion;
            if (changedSource)
            {
                sourceVersion = controller.SourceVersion;
                IndexReplayScores();
            }

            bool changedFrame = frame != displayedFrame || changedSource || seeked;
            if (changedFrame)
                ShowFrame(frame, !changedSource && !seeked && displayedFrame != null && frame.tick > displayedFrame.tick);
            if (displayedSide != controller.Side)
            {
                displayedSide = controller.Side;
                for (int i = 0; i < perspective.Length; i++)
                    SurfaceColor(perspective[i], i == displayedSide + 1, i == 1 ? Red : i == 2 ? Blue : Signal);
                RefreshDetails(frame);
            }
            else if (changedFrame)
                RefreshDetails(frame);

            displayedFrame = frame;
            seekVersion = controller.Playback.SeekVersion;
            RefreshControls(frame, changedFrame, changedSource);
            AnimateScores();
        }

        private void IndexReplayScores()
        {
            var frames = controller.Playback.Frames;
            bool frontline = frames[0].rulesVersion.Contains(RelayFrontlineDefinition.FeatureSet);
            SetText(chapters[2].GetComponentInChildren<Text>(), frontline ? "前线争夺" : "急报争夺");
            chapterTicks[2] = frontline ? RelayFrontlineDefinition.FirstTick : 1750;
            chapterTicks[1] = -1;
            chapterTicks[4] = frames.Count - 1;
            if (scoreAtOrBefore.Length != frames.Count)
                scoreAtOrBefore = new int[frames.Count];
            int last = -1;
            for (int i = 0; i < frames.Count; i++)
            {
                if (!string.IsNullOrEmpty(frames[i].latestScore)) last = i;
                if (chapterTicks[1] < 0 && (frames[i].scoreHalfPoints[0] != 0 || frames[i].scoreHalfPoints[1] != 0))
                    chapterTicks[1] = i;
                scoreAtOrBefore[i] = last;
            }
        }

        private void ShowFrame(ObserverFrame frame, bool continuous)
        {
            if (!continuous)
            {
                lastScore = "";
                ResetScoreAnimation();
            }
            if (controller.IsLive)
            {
                if (!string.IsNullOrEmpty(frame.latestScore)) lastScore = LastLine(frame.latestScore);
            }
            else
            {
                int scoreFrame = scoreAtOrBefore[controller.Playback.Index];
                if (scoreFrame >= 0) lastScore = LastLine(controller.Playback.Frames[scoreFrame].latestScore);
            }
            bool scoreChanged = false;
            for (int side = 0; side < scores.Length; side++)
            {
                SetText(scores[side], Points(frame.scoreHalfPoints[side]));
                if (!continuous || frame.scoreHalfPoints[side] == displayedFrame.scoreHalfPoints[side]) continue;
                if (!scoreChanged) Array.Clear(deltas, 0, deltas.Length);
                deltas[side] = frame.scoreHalfPoints[side] - displayedFrame.scoreHalfPoints[side];
                scoreChanged = true;
            }
            if (scoreChanged)
            {
                scoreSignalTime = Time.unscaledTime + .75f;
                recentPulseColor = deltas[0] == 0 ? Blue : deltas[1] == 0 ? Red : Signal;
            }
            eventLog.Accept(sourceVersion, frame.tick, frame.eventText);
            SetText(eventLogText, string.IsNullOrEmpty(eventLog.Text) ? "单位开始行动后，这里会记录已发生的事件。" : eventLog.Text);
            graph.Frames = controller.IsLive ? controller.LiveBuffer.History : controller.Playback.Frames;
            graph.Last = controller.IsLive ? graph.Frames.Count - 1 : controller.Playback.Index;
            graph.Live = controller.IsLive;
            graph.SetVerticesDirty();
        }

        private void RefreshDetails(ObserverFrame frame)
        {
            string weather = frame.weather == "storm" ? "雷暴 · 覆盖缩小" : frame.weather == "interference" ? "强干扰 · 覆盖缩小" : "晴朗";
            int ticksPerSecond = controller.IsLive ? 10 : controller.Playback.TicksPerSecond;
            string upcoming = frame.nextEventTick < 0 ? "" : "    下次事件 " + Clock(Math.Max(0, frame.nextEventTick - frame.tick) / ticksPerSecond);
            SetText(conditions, "天气  " + weather + upcoming);
            SetText(phase, frame.matchSummary);
            for (int side = 0; side < 2; side++)
            {
                string breakdown = Summary(frame.scoreBreakdown, side);
                SetText(teamScores[side], Summary(frame.teamSummary, side) + "\n" + (breakdown.Length == 0 ? "暂未得分" : breakdown));
                SetText(teamRosters[side], Summary(frame.unitRoster, side));
                teamRosters[side].transform.parent.gameObject.SetActive(controller.Side < 0 || controller.Side == side);
            }
            ((RectTransform)teamRosters[1].transform.parent).anchoredPosition = new Vector2(0, controller.Side == 1 ? -306 : -501);
        }

        private void RefreshControls(ObserverFrame frame, bool changedFrame, bool changedSource)
        {
            bool live = controller.IsLive;
            bool hasError = !string.IsNullOrEmpty(controller.Error);
            int rate = live ? 10 : controller.Playback.TicksPerSecond;
            int lastTick = live ? frame.durationTicks : controller.Playback.Frames.Count - 1;
            if (changedFrame)
            {
                SetText(clock, Clock(Math.Max(0, lastTick - frame.tick) / rate));
                SetText(elapsed, Clock(frame.tick / rate) + " / " + Clock(lastTick / rate));
                SetText(recent, string.IsNullOrEmpty(lastScore) ? "首次得分后在此显示任务与分数" : "最近得分  ·  " + lastScore);
                if (changedSource) timeline.SetValueWithoutNotify(0);
                timeline.maxValue = lastTick;
                timelineIndex = live ? frame.tick : controller.Playback.Index;
                timeline.SetValueWithoutNotify(timelineIndex);
                MarkChapters(frame.tick, lastTick, live, changedSource);
            }
            SetText(source, live ? (controller.Hold ? "实时 · 暂停" : controller.LiveBuffer.Current == null ? "实时 · 连接中" : "实时观战") :
                frame.rulesVersion == "observer-fixture" ? "短演示" : "本地回放");
            source.color = live && !controller.Hold ? Signal : Muted;
            SetText(motionLabel, motionEnabled ? "动效开" : "动效关");
            SetText(playing, live ? (controller.Hold ? "回到实时" : "暂停显示") : controller.Playback.Playing ? "暂停" :
                controller.Playback.Index == lastTick && lastTick > 0 ? "重播" : "播放");
            SetText(connectLabel, live ? "断开连接" : "连接观战");
            SetText(notice, hasError ? controller.Error : live ? controller.Status : "时间轴可拖动  ·  关键阶段可跳转");
            notice.color = hasError ? Red : Muted;
            if (changedSource || displayedSpeed != controller.Playback.Speed)
            {
                displayedSpeed = controller.Playback.Speed;
                step.interactable = !live;
                timeline.interactable = !live;
                for (int i = 0; i < speedButtons.Length; i++)
                {
                    speedButtons[i].interactable = !live;
                    SurfaceColor(speedButtons[i], Speeds[i] == displayedSpeed && !live, Signal);
                }
            }

            string selectionText = "点击场上单位查看行动与坐标";
            bool canFollow = false;
            foreach (var entity in frame.entities)
                if (entity.id == map.Selected && frame.Visible(entity, controller.Side))
                {
                    selectionText = entity.label + "\n" + entity.x.ToString("0.0") + ", " + entity.y.ToString("0.0") + (entity.suppressed ? "   受压制" : "");
                    canFollow = true;
                    break;
                }
            SetText(selection, selectionText);
            followUnit.interactable = canFollow;
            SurfaceColor(followUnit, map.Follow && canFollow, Signal);
            SurfaceColor(followEvent, map.FollowEvents, Signal);
        }

        private void MarkChapters(int currentTick, int lastTick, bool live, bool changedSource)
        {
            int activeChapter = 0;
            for (int i = 0; i < chapters.Length; i++)
            {
                int tick = chapterTicks[i];
                bool available = tick >= 0 && tick <= lastTick;
                if (available && currentTick >= tick) activeChapter = i;
                if (!changedSource) continue;
                chapters[i].interactable = (available && !live) || i == 4;
                markers[i].gameObject.SetActive(available && !live);
                if (!available || live) continue;
                float position = lastTick == 0 ? 0 : (float)tick / lastTick;
                markers[i].anchorMin = markers[i].anchorMax = new Vector2(position, 1);
                markers[i].anchoredPosition = new Vector2(-1, 3);
            }
            if (changedSource || activeChapter != displayedChapter)
            {
                displayedChapter = activeChapter;
                for (int i = 0; i < chapters.Length; i++)
                    SurfaceColor(chapters[i], i == activeChapter && !live, Signal);
            }
        }

        private void AnimateScores()
        {
            bool running = controller.IsLive ? !controller.Hold : controller.Playback.Playing;
            float intensity = motionEnabled && running ? Mathf.Clamp01((scoreSignalTime - Time.unscaledTime) / .75f) : 0;
            for (int side = 0; side < scores.Length; side++)
            {
                Color team = side == 0 ? Red : Blue;
                bool active = deltas[side] != 0 && intensity > 0;
                scoreCards[side].color = Color.Lerp(Raised, team, active ? Mathf.Sin(intensity * Mathf.PI) * .27f : 0);
                gains[side].color = new Color(team.r, team.g, team.b, Mathf.Clamp01(intensity * 3));
                SetText(gains[side], active ? (deltas[side] > 0 ? "+" : "") + Points(deltas[side]) : "");
            }
            recentSignal.color = Color.Lerp(Signal, recentPulseColor, intensity);
            if (intensity == 0 && scoreSignalTime != 0) ResetScoreAnimation();
        }

        private void ToggleMotion()
        {
            motionEnabled = !motionEnabled;
            map.MotionEnabled = motionEnabled;
            PlayerPrefs.SetInt(MotionPreference, motionEnabled ? 1 : 0);
            ResetScoreAnimation();
        }

        private void ResetScoreAnimation()
        {
            scoreSignalTime = 0;
            Array.Clear(deltas, 0, deltas.Length);
        }

        private void ShowSection(int section)
        {
            for (int i = 0; i < sections.Length; i++)
            {
                sections[i].gameObject.SetActive(i == section);
                SurfaceColor(tabs[i], i == section, Signal);
            }
            sidebarScroll.StopMovement();
            sidebarScroll.content = sections[section];
            sidebarScroll.verticalNormalizedPosition = 1;
        }

        private void ShowFinalScores()
        {
            if (!controller.IsLive)
            {
                controller.Playback.Seek(controller.Playback.Frames.Count - 1);
                controller.Playback.Playing = false;
                timelineIndex = controller.Playback.Index;
                timeline.SetValueWithoutNotify(timelineIndex);
            }
            ShowSection(1);
        }

        private void Jump(int tick)
        {
            if (controller.IsLive) return;
            controller.Playback.Seek(tick);
            controller.Playback.Playing = true;
            if (sidebarScroll.content != sections[0]) ShowSection(0);
        }

        private void TogglePlayback()
        {
            if (!controller.IsLive && !controller.Playback.Playing && controller.Playback.Index == controller.Playback.Frames.Count - 1)
                controller.Playback.Seek(0);
            controller.TogglePlayback();
        }

        private static string Points(int halfPoints) => (halfPoints / 2f).ToString("0.#");
        private static string Clock(int seconds) => (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        private static string Summary(string[] values, int side) => values != null && values.Length > side ? values[side] ?? "" : "";
        private static string LastLine(string value) => value.Substring(value.LastIndexOf('\n') + 1).Trim();

        private static void SetText(Text field, string value)
        {
            if (field.text != value) field.text = value;
        }

        private static void Horizontal(RectTransform rect, float left, float right)
        {
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, rect.offsetMin.y);
            rect.offsetMax = new Vector2(-right, rect.offsetMax.y);
        }

        private static void Right(RectTransform rect, float inset)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
            rect.anchoredPosition = new Vector2(-inset, rect.anchoredPosition.y);
        }

        private static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private static Image Surface(RectTransform rect, Color color, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private Text Label(Transform parent, string value, float x, float y, float width, float height, int size, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var text = Rect(parent, value.Length == 0 ? "Label" : value, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.text = value;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.supportRichText = false;
            return text;
        }

        private Button Button(Transform parent, string name, string caption, float x, float y, float width, float height, UnityEngine.Events.UnityAction action)
        {
            var rect = Rect(parent, name, x, y, width, height);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = Surface(rect, Raised, true);
            var colors = button.colors;
            colors.highlightedColor = Color.white * 1.22f;
            colors.selectedColor = new Color32(187, 218, 223, 255);
            colors.pressedColor = new Color32(135, 169, 179, 255);
            colors.disabledColor = new Color32(118, 142, 149, 168);
            colors.fadeDuration = .12f;
            button.colors = colors;
            Label(rect, caption, 2, 0, width - 4, height, 13, Ink, TextAnchor.MiddleCenter);
            button.onClick.AddListener(action);
            return button;
        }

        private static void SurfaceColor(Button button, bool active, Color accent)
        {
            button.image.color = active ? accent : Raised;
            button.GetComponentInChildren<Text>(true).color = active ? Backdrop : button.interactable ? Ink : Muted;
        }

        private InputField Input(Transform parent, string caption, float y, bool password)
        {
            var rect = Rect(parent, caption, 0, y, 300, 35);
            var field = rect.gameObject.AddComponent<InputField>();
            field.targetGraphic = Surface(rect, Backdrop, true);
            field.textComponent = Label(rect, "", 8, 0, 284, 35, 14, Ink);
            field.placeholder = Label(rect, caption, 8, 0, 284, 35, 14, Muted);
            if (password) field.contentType = InputField.ContentType.Password;
            return field;
        }
    }
}
