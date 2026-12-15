using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace GameProject3D.Networking.Editor
{
    public static class NetcodeBakeoffBuilder
    {
        public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, "Windows", "Bakeoff.exe");
        public static void BuildLinux() => Build(BuildTarget.StandaloneLinux64, "Linux", "Bakeoff.x86_64");

        private static void Build(BuildTarget target, string platform, string executable)
        {
            string directory = Path.Combine(Path.GetTempPath(), "GameProject3D_NetcodeBakeoff", platform);
            Directory.CreateDirectory(directory);
            // The same stripped binary runs as server or bot. Selecting the scene on this
            // request avoids changing the project's saved build scene list or saving any scene.
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/SampleScene.unity" },
                target = target,
                subtarget = (int)StandaloneBuildSubtarget.Server,
                locationPathName = Path.Combine(directory, executable),
                options = BuildOptions.StrictMode
            });
            if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors != 0)
                throw new InvalidOperationException("ERR_BAKEOFF_BUILD");
        }
    }
}
