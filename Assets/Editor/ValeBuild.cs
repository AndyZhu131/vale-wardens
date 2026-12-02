using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ValeWardens
{
    public static class ValeBuild
    {
        public static void Windows()
        {
            var args = Environment.GetCommandLineArgs();
            int position = Array.IndexOf(args, "-valeOutput");
            if (position < 0 || position + 1 >= args.Length)
                throw new ArgumentException("Pass -valeOutput followed by a Windows executable path.");
            string output = Path.GetFullPath(args[position + 1]);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            PlayerSettings.productName = "Vale Wardens";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 800;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;

            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/FloodWatch.unity" },
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            if (result.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"Windows build failed: {result.summary.result}");
        }
    }
}
