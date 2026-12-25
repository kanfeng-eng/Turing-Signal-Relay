using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Networking;

namespace TuringSignalRelay
{
    public sealed class ObserverController : MonoBehaviour
    {
        private readonly ObserverPlayback playback = new ObserverPlayback();
        public ObserverPlayback Playback
        {
            get
            {
                return playback;
            }
        }
        private readonly LiveFrameBuffer liveBuffer = new LiveFrameBuffer();
        public LiveFrameBuffer LiveBuffer
        {
            get
            {
                return liveBuffer;
            }
        }
        private string status = "Local fixture";
        public string Status
        {
            get
            {
                return status;
            }
            private set
            {
                status = value;
            }
        }
        private string error = "";
        public string Error
        {
            get
            {
                return error;
            }
            private set
            {
                error = value;
            }
        }
        private int side = -1;
        public int Side
        {
            get
            {
                return side;
            }
            private set
            {
                side = value;
            }
        }
        public bool IsLive
        {
            get; private set;
        }
        public bool Hold
        {
            get; private set;
        }
        private string endpoint = "", token = "";
        private int generation;
#if UNITY_WEBGL && !UNITY_EDITOR
        private bool webReplayLoaded;
        private float nextWebReport;
        private int webReportedTick = -1;
        private bool webReportedPlaying;
#endif
        public int SourceVersion { get; private set; }
        private UnityWebRequest pendingRequest;
        private readonly ObserverFrame waiting = new ObserverFrame
        {
            protocolVersion = 1,
            type = "observer-frame",
            terrain = new int[9216],
            visibleToMask = new int[9216],
            rulesVersion = "waiting-for-live-frame"
        };
        public ObserverFrame Frame
        {
            get
            {
                return IsLive ? LiveBuffer.Current ?? waiting : Playback.Current;
            }
        }

        private void Start()
        {
            if (Application.isBatchMode)
            {
                enabled = false;
                return;
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            Application.runInBackground = true;
            LoadDemo();
            Status = "正在等待网页加载比赛回放";
#else
            string[] arguments = Environment.GetCommandLineArgs();
            if (Array.IndexOf(arguments, "-screen-width") < 0 && Array.IndexOf(arguments, "-screen-height") < 0 && Array.IndexOf(arguments, "-screen-fullscreen") < 0)
                Screen.SetResolution(Math.Min(2560, Display.main.systemWidth - 100), Math.Min(1600, Display.main.systemHeight - 160), false);
            string example = Path.GetFullPath(Path.Combine(Application.dataPath, "../examples/showcase-1.replay.json"));
            if (File.Exists(example)) {
                LoadReplay(example);
                if (Error == "")
                {
                    Status = Frame.rulesVersion.EndsWith("/" + RelayFrontlineDefinition.FeatureSet, StringComparison.Ordinal)
                        ? "完整示范对局 · 前线组网 vs 机动增援" : "完整示范对局 · 工程组网 vs 运输争分";
                    Playback.Playing = true;
                }
                else LoadDemo();
            } else LoadDemo();
#endif
            var hud = gameObject.AddComponent<ObserverHud>();
            hud.Initialize(this);
#if !UNITY_WEBGL || UNITY_EDITOR
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-stage") >= 0)
                PresentationCommand("stage-on");
#endif
            StartCoroutine(Poll());
            ReportWeb("ready");
        }
        public void LoadDemo()
        {
            Status = "30秒界面演示 · 完整比赛请打开 examples/showcase-1.replay.json";
            var demo = Resources.Load<TextAsset>("ObserverDemo");
            using (var input = new MemoryStream(demo.bytes))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var reader = new StreamReader(gzip))
                Playback.Load(reader.ReadToEnd());
            SourceVersion++;
        }
        private void Update()
        {
            if (!IsLive)
                Playback.Advance(Time.unscaledDeltaTime);
#if UNITY_WEBGL && !UNITY_EDITOR
            if (webReplayLoaded && Playback.Frames.Count > 0 && Time.unscaledTime >= nextWebReport &&
                (Playback.Current.tick != webReportedTick || Playback.Playing != webReportedPlaying))
            {
                nextWebReport = Time.unscaledTime + .25f;
                ReportWeb("playback");
            }
#endif
        }
        public void SelectSide(int side)
        {
            if (side < -1 || side > 1)
                throw new ArgumentOutOfRangeException("side");
            Side = side;
        }
        public void TogglePlayback()
        {
            if (IsLive)
            {
                Hold = !Hold;
                generation++;
                if (pendingRequest != null)
                    pendingRequest.Abort();
            }
            else
                Playback.Playing = !Playback.Playing;
        }
        public void LoadReplay(string path)
        {
            try
            {
                if (path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                    Playback.LoadBootstrap(path);
                else
                    Playback.Load(File.ReadAllText(path));
                IsLive = false;
                generation++;
                if (pendingRequest != null)
                    pendingRequest.Abort();
                Status = "Replay loaded";
                Error = "";
                SourceVersion++;
            }
            catch (Exception exception) { Playback.Playing = false; Error = "Load failed: " + exception.Message; }
        }
        [UnityEngine.Scripting.Preserve]
        public void LoadReplayText(string text)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            webReplayLoaded = false;
            Playback.Playing = false;
            StartCoroutine(LoadWebReplay(text));
#else
            try
            {
                Playback.Load(text);
                FinishWebReplay();
            }
            catch (Exception exception)
            {
                Playback.Playing = false;
                Error = "回放加载失败：" + exception.Message;
                ReportWeb("error", Error);
            }
#endif
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        private IEnumerator LoadWebReplay(string text)
        {
            using (var steps = Playback.LoadSteps(text).GetEnumerator())
            {
                bool more = true;
                while (more)
                {
                    Exception failure = null;
                    float deadline = Time.realtimeSinceStartup + .010f;
                    try
                    {
                        do
                        {
                            more = steps.MoveNext();
                        }
                        while (more && Time.realtimeSinceStartup < deadline);
                    }
                    catch (Exception exception) { failure = exception; }
                    if (failure != null)
                    {
                        Error = "回放加载失败：" + failure.Message;
                        ReportWeb("error", Error);
                        yield break;
                    }
                    if (more) yield return null;
                }
            }
            FinishWebReplay();
        }
#endif
        private void FinishWebReplay()
        {
            IsLive = false;
            Hold = false;
            generation++;
            if (pendingRequest != null) pendingRequest.Abort();
            Status = "网页比赛回放已加载";
            Error = "";
            SourceVersion++;
#if UNITY_WEBGL && !UNITY_EDITOR
            webReplayLoaded = true;
#endif
            ReportWeb("loaded");
        }
        [UnityEngine.Scripting.Preserve]
        public void PresentationCommand(string command)
        {
            if (string.IsNullOrEmpty(command)) return;
            if (command == "stage-on" || command == "stage-off")
            {
                bool stageOn = command == "stage-on";
                var hud = GetComponent<ObserverHud>();
                if (hud != null) hud.SetStageMode(stageOn);
                foreach (var map in GetComponentsInChildren<ObserverMap>(true))
                    if (!map.Mini) map.SetStageMode(stageOn);
                return;
            }
            foreach (var map in GetComponentsInChildren<ObserverMap>(true))
            {
                if (map.Mini) continue;
                if (command == "ordinary" || command == "finals") map.SelectQuality(command == "finals");
                else if (command == "director-on" || command == "director-off") map.Director.Enable(command == "director-on");
                else if (command.StartsWith("camera-preset:", StringComparison.Ordinal))
                    map.ApplyCameraPreset(command.Substring(14));
                else if (command.StartsWith("camera:", StringComparison.Ordinal))
                {
                    string[] parts = command.Substring(7).Split(',');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var style = System.Globalization.NumberStyles.Float;
                    if (parts.Length >= 3 &&
                        float.TryParse(parts[0], style, inv, out float z) &&
                        float.TryParse(parts[1], style, inv, out float x) &&
                        float.TryParse(parts[2], style, inv, out float y))
                    {
                        float hold = parts.Length >= 4 && float.TryParse(parts[3], style, inv, out float h) ? h : 8f;
                        map.ApplyCameraView(z, x, y, hold);
                    }
                }
            }
        }
        [UnityEngine.Scripting.Preserve]
        public void ReplayCommand(string command)
        {
            if (Playback.Frames.Count == 0 || IsLive || string.IsNullOrEmpty(command)) return;
            if (command == "play")
            {
                if (Playback.Index == Playback.Frames.Count - 1) Playback.Seek(0);
                Playback.Playing = true;
            }
            else if (command == "pause") Playback.Playing = false;
            else if (command.StartsWith("seek-play:", StringComparison.Ordinal) && int.TryParse(command.Substring(10), out var jumpTick))
            {
                Playback.Seek(jumpTick);
                Playback.Playing = true;
            }
            else if (command.StartsWith("seek:", StringComparison.Ordinal) && int.TryParse(command.Substring(5), out var tick))
            {
                Playback.Playing = false;
                Playback.Seek(tick);
            }
            else if (command.StartsWith("speed:", StringComparison.Ordinal) &&
                float.TryParse(command.Substring(6), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var speed) &&
                float.IsFinite(speed) && speed >= .25f && speed <= 4f)
            {
                Playback.Speed = speed;
            }
            else return;
            ReportWeb("playback");
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void RelayObserverMessage(string state, int tick, int durationTicks, int frames, int playing, string message);
#endif
        private void ReportWeb(string state, string message = "")
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            webReportedTick = Playback.Frames.Count == 0 ? 0 : Playback.Current.tick;
            webReportedPlaying = Playback.Playing;
            RelayObserverMessage(state, Playback.Frames.Count == 0 ? 0 : Playback.Current.tick,
                Playback.Frames.Count == 0 ? 0 : Playback.Frames[Playback.Frames.Count - 1].tick,
                Playback.Frames.Count, Playback.Playing ? 1 : 0, message);
#endif
        }
        public void ConnectionSettings(string address, string accessToken)
        {
            if (endpoint == address && token == accessToken)
                return;
            endpoint = address;
            token = accessToken;
            if (pendingRequest != null)
                pendingRequest.Abort();
            if (IsLive)
            {
                IsLive = false;
                generation++;
                LiveBuffer.Reset();
                Status = "Connection changed. Press Connect.";
                SourceVersion++;
            }
        }
        public void ToggleConnection()
        {
            generation++;
            if (pendingRequest != null)
                pendingRequest.Abort();
            if (IsLive)
            {
                IsLive = false;
                Status = "Disconnected";
                SourceVersion++;
                return;
            }
            Uri uri;
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out uri) || !(uri.Scheme == "https" || uri.Scheme == "http"))
            {
                Error = "Use an HTTP or HTTPS snapshot URL.";
                return;
            }
            IsLive = true;
            SourceVersion++;
            Hold = false;
            LiveBuffer.Reset();
            Status = "Connecting";
            Error = "";
        }
        private IEnumerator Poll()
        {
            while (true)
            {
                if (IsLive && !Hold)
                {
                    int requestedGeneration = generation;
                    using (var request = UnityWebRequest.Get(endpoint))
                    {
                        pendingRequest = request;
                        try
                        {
                            request.timeout = 5;
                            request.redirectLimit = 0;
                            if (!string.IsNullOrWhiteSpace(token))
                                request.SetRequestHeader("Authorization", "Bearer " + token);
                            yield return request.SendWebRequest();
                            if (IsLive && !Hold && requestedGeneration == generation)
                            {
                                if (request.result != UnityWebRequest.Result.Success)
                                    Status = "Disconnected: " + request.error;
                                else
                                {
                                    try
                                    {
                                        LiveBuffer.AcceptJson(request.downloadHandler.text);
                                        Status = "Live / " + LiveBuffer.Status + " / tick " + LiveBuffer.Current.tick;
                                    }
                                    catch (Exception exception) { Status = "Invalid live frame: " + exception.Message; }
                                }
                            }
                        }
                        finally { pendingRequest = null; }
                    }
                }
                yield return new WaitForSecondsRealtime(.5f);
            }
        }
        private void OnDestroy()
        {
            if (pendingRequest != null)
                pendingRequest.Abort();
        }
    }
}
