using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    public static class BuildObserverWebGL
    {
        [Serializable]
        private sealed class WebConfig
        {
            public string loaderUrl, dataUrl, frameworkUrl, codeUrl;
            public string streamingAssetsUrl = "StreamingAssets";
            public string companyName = "Turing Signal Relay";
            public string productName = "电波接力";
            public string productVersion = "1.0";
            public bool ownReplaySupported = true;
        }

        public static void Build()
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-observerWebOutput");
            if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Expected -observerWebOutput PATH");
            string output = Path.GetFullPath(args[index + 1]);
            if (Directory.Exists(output)) throw new IOException("Use a new WebGL output directory.");
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
                throw new InvalidOperationException("Install the Unity Web build support module.");
            Relay3DAssets.Prepare();
            if (Array.IndexOf(args, "-observerReplayDirectory") >= 0) ObserverWebChecks.Run();
            PlayerSettings.productName = "Turing Signal Relay";
            PlayerSettings.WebGL.template = "PROJECT:RelayObserver";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.nameFilesAsHashes = true;
            PlayerSettings.WebGL.threadsSupport = false;
            PlayerSettings.WebGL.initialMemorySize = 256;
            PlayerSettings.WebGL.maximumMemorySize = 1024;
            PlayerSettings.WebGL.memoryGrowthMode = WebGLMemoryGrowthMode.Geometric;
            PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.WebGL, Il2CppCompilerConfiguration.Release);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new[] { "Assets/Game/Scenes/Observer.unity" }, target = BuildTarget.WebGL,
                locationPathName = output, options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("WebGL build failed: " + report.summary.result);
            string[] files = Directory.GetFiles(Path.Combine(output, "Build"));
            string Url(string suffix) => "Build/" + Path.GetFileName(files.Single(path => path.EndsWith(suffix, StringComparison.Ordinal)));
            File.WriteAllText(Path.Combine(output, "observer-config.json"), JsonUtility.ToJson(new WebConfig {
                loaderUrl = Url(".loader.js"), dataUrl = Url(".data.gz"),
                frameworkUrl = Url(".framework.js.gz"), codeUrl = Url(".wasm.gz")
            }, true));
            string notices = Path.Combine(output, "ThirdParty");
            Directory.CreateDirectory(notices);
            File.Copy(Path.Combine(Application.dataPath, "Game/Art/ObserverFonts/OFL.txt"), Path.Combine(notices, "ObserverFont-OFL.txt"));
            File.Copy(Path.Combine(Application.dataPath, "Game/Art/ObserverFonts/SOURCE.json"), Path.Combine(notices, "ObserverFont-SOURCE.json"));
            File.Copy(Path.Combine(Application.dataPath, "Resources/RelayValley/LICENSE.txt"), Path.Combine(notices, "KayKit-Valley-CC0.txt"));
            File.Copy(Path.Combine(Application.dataPath, "Resources/RelayValley/SOURCE.json"), Path.Combine(notices, "KayKit-Valley-SOURCE.json"));
            // Unity copies even unreferenced legacy template siblings to this newly created output.
            File.Delete(Path.Combine(output, "observer.js"));
            File.Delete(Path.Combine(output, "observer.css"));
            Debug.Log("OBSERVER_WEBGL_BUILD_COMPLETED " + output);
        }
    }
}
