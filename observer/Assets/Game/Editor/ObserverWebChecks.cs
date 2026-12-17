using System;
using System.IO;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    public static class ObserverWebChecks
    {
        public static void Run()
        {
            var root = new GameObject("Web replay bridge checks");
            try
            {
                var controller = root.AddComponent<ObserverController>();
                controller.enabled = false;
                controller.LoadDemo();
                var frames = controller.Playback.Frames;
                controller.LoadReplayText(JsonUtility.ToJson(new ObserverRecording {
                    type = "observer-recording", replayVersion = 1, ticksPerSecond = 10,
                    frames = new[] { frames[0], frames[1], frames[2] }
                }));
                Require(controller.Error == "" && controller.Playback.Frames.Count == 3, "Short replay text bridge failed.");
                controller.ReplayCommand("play");
                controller.Playback.Advance(.1);
                controller.ReplayCommand("pause");
                controller.Playback.Advance(100);
                Require(controller.Frame.tick == 1 && !controller.Playback.Playing, "Web pause advanced the clock.");
                controller.ReplayCommand("seek:2");
                Require(controller.Frame.tick == 2 && !controller.Playback.Playing, "Web seek failed.");
                controller.LoadReplayText("{\"type\":\"invalid\"}");
                Require(controller.Error != "" && controller.Frame.tick == 2, "Invalid replay changed the current frame.");
                string[] args = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(args, "-observerReplayDirectory");
                if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Expected -observerReplayDirectory PATH");
                for (int game = 1; game <= 2; game++)
                {
                    controller.LoadReplayText(File.ReadAllText(Path.Combine(args[index + 1], "showcase-" + game + ".replay.json")));
                    Require(controller.Error == "" && controller.Playback.Frames.Count == 9001, "Full replay text bridge failed for game " + game);
                    foreach (int tick in new[] { 0, 1750, 4500, 9000 })
                    {
                        controller.ReplayCommand("seek:" + tick);
                        Require(controller.Frame.tick == tick && !controller.Playback.Playing, "Full replay seek failed.");
                        controller.Frame.Validate();
                    }
                    Debug.Log("OBSERVER_WEB_REPLAY_CHECK_PASSED game=" + game + " ticks=9000 score=" + string.Join(",", controller.Frame.scoreHalfPoints));
                }
                int decisiveIndex = Array.IndexOf(args, "-observerDecisiveDirectory");
                if (decisiveIndex >= 0)
                    foreach (string name in new[] { "duel-attack.replay.json", "duel-defense.replay.json" })
                    {
                        controller.LoadReplayText(File.ReadAllText(Path.Combine(args[decisiveIndex + 1], name)));
                        Require(controller.Error == "" && controller.Playback.Frames.Count > 100 && controller.Playback.Frames.Count <= 1801, "Decisive replay failed.");
                        controller.ReplayCommand("seek:" + (controller.Playback.Frames.Count - 1));
                        Require(controller.Frame.matchSummary.Contains("获胜"), "Decisive winner missing from HUD.");
                        Debug.Log("OBSERVER_DECISIVE_REPLAY_PASSED " + name + " tick=" + controller.Frame.tick);
                    }
                int frontlineIndex = Array.IndexOf(args, "-observerFrontlineReplay");
                if (frontlineIndex >= 0)
                {
                    controller.LoadReplayText(File.ReadAllText(args[frontlineIndex + 1]));
                    Require(controller.Error == "" && controller.Playback.Frames.Count == 9001, "Frontline replay failed.");
                    controller.ReplayCommand("seek:" + RelayFrontlineDefinition.FirstTick);
                    Require(Array.Exists(controller.Frame.entities, entity => entity.activity == "frontline" && entity.zoneWidth > 0), "Central zone missing.");
                    controller.ReplayCommand("seek:" + (RelayFrontlineDefinition.FirstTick + RelayFrontlineDefinition.PeriodTicks));
                    Require(Array.FindAll(controller.Frame.entities, entity => entity.activity == "frontline").Length == 2, "Both flanks must open together.");
                    Require(System.Linq.Enumerable.Any(controller.Playback.Frames, frame => frame.latestScore.Contains("夺取")), "Frontline score missing from HUD.");
                    controller.ReplayCommand("seek:9000");
                    Require(controller.Frame.tick == 9000, "Frontline final seek failed.");
                    Debug.Log("OBSERVER_FRONTLINE_REPLAY_PASSED ticks=9000 center=1 flanks=2 score=true");
                }
                Debug.Log("OBSERVER_WEB_CHECKS_PASSED short=3 games=2 ticks=9000 pause=true seek=true invalidReplay=true");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
