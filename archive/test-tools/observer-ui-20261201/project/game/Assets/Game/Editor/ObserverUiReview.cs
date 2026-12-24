using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TuringSignalRelay.Editor
{
    public static class ObserverUiReview
    {
        public static void Run()
        {
            Observer3DChecks.Run();
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string output = Path.GetFullPath(Path.Combine(project, ".."));
            var root = new GameObject("Live observer preview");
            var camera = new GameObject("UI capture").AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(10, 20, 31, 255);
            camera.cullingMask = ~(1 << 31);
            var source = root.AddComponent<ObserverController>();
            source.enabled = false;
            source.LoadDemo();
            source.LoadReplay(Path.Combine(project, "artifacts/showcase-20261127/series/game-1/relay.replay.json"));
            Require(source.Error == "", source.Error);
            root.AddComponent<ObserverHud>().Initialize(source);
            var canvas = root.GetComponentInChildren<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1;
            var frames = source.Playback.Frames;
            int index = Enumerable.Range(1000, frames.Count - 1000).First(i => frames[i].eventFocusId >= 0 && !frames[i].scoreHalfPoints.SequenceEqual(frames[i - 1].scoreHalfPoints) && frames[i].entities.Any(entity => entity.id == frames[i].eventFocusId));
            Require(index >= 1000, "No visible scoring event.");
            source.Playback.Seek(index - 1);
            ObserverInteractionChecks.Render(root);
            var motion = root.GetComponentsInChildren<Button>().First(button => button.name == "Motion");
            if (motion.GetComponentInChildren<Text>().text != "动效开")
            {
                motion.onClick.Invoke();
                ObserverInteractionChecks.Render(root);
            }
            source.Playback.Playing = true;
            source.Playback.Advance(1.01 / source.Playback.TicksPerSecond);
            ObserverInteractionChecks.Render(root);
            Require(ReferenceEquals(source.Frame, frames[index]), $"No scoring frame. Expected index {index} (tick {frames[index].tick}), observed {source.Playback.Index} (tick {source.Frame.tick}) at {source.Playback.TicksPerSecond} Hz.");
            var scoreboard = canvas.transform.Find("Match header/Scoreboard");
            var map = root.GetComponentsInChildren<ObserverMap>().First(view => !view.Mini);
            var ring = map.transform.Find("World/Battlefield event pulse").GetComponent<ObserverRangeRing>();
            Require(ring.enabled, "Visible event did not pulse on the battlefield.");
            Require(HasGain(scoreboard), "Continuous scoring did not highlight a score gain.");
            Capture(root, camera, output, "观战界面-得分", 1600, 1000);
            source.Playback.Playing = false;
            ObserverInteractionChecks.Render(root);
            Require(!ring.enabled && !HasGain(scoreboard), "Pause left an active score animation.");
            source.Playback.Seek(4800);
            source.Playback.Playing = true;
            ObserverInteractionChecks.Render(root);
            Require(!ring.enabled && !HasGain(scoreboard), "Seeking triggered a score animation.");
            source.Playback.Playing = false;
            Capture(root, camera, output, "观战界面-紧凑窗口", 960, 600);
            var finalScores = root.GetComponentsInChildren<Button>().First(button => button.name == "终局分账");
            finalScores.onClick.Invoke();
            ObserverInteractionChecks.Render(root);
            Require(root.GetComponentInChildren<ScrollRect>().content.name == "双方分账内容", "Final score chapter did not open the breakdown.");
            Capture(root, camera, output, "观战界面-终局分账", 1600, 1000);
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(camera.gameObject);
            Debug.Log("OBSERVER_UI_PREVIEW_PASSED three renders, score flash, pause, seek, end ledger");
        }

        private static bool HasGain(Transform scoreboard) =>
            scoreboard.GetComponentsInChildren<Text>().Any(label => label.text.StartsWith("+", StringComparison.Ordinal));

        private static void Capture(GameObject root, Camera camera, string output, string name, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            ObserverInteractionChecks.Render(root);
            camera.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            var pixels = new Texture2D(w, h, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            pixels.Apply();
            File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG());
            RenderTexture.active = previous;
            camera.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(pixels);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        private static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
    }
}



