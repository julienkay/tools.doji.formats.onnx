using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Doji.ONNX.Benchmarks
{
    public static class PlayerBuild
    {
        public static void Run()
        {
            string backend = Environment.GetEnvironmentVariable("DOJI_ONNX_PLAYER_BACKEND") ?? "IL2CPP";
            string executable = Environment.GetEnvironmentVariable("DOJI_ONNX_PLAYER_EXECUTABLE")
                ?? throw new ArgumentException("Set DOJI_ONNX_PLAYER_EXECUTABLE.");
            Directory.CreateDirectory(Path.GetDirectoryName(executable));
            var target = NamedBuildTarget.Standalone;
            PlayerSettings.SetScriptingBackend(target, backend == "IL2CPP" ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x);
            if (backend == "IL2CPP") PlayerSettings.SetIl2CppCompilerConfiguration(target, Il2CppCompilerConfiguration.Release);
            PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.Minimal);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, "Assets/Benchmark.unity");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Benchmark.unity" }, locationPathName = executable,
                target = BuildTarget.StandaloneWindows64, options = BuildOptions.StrictMode
            });
            File.WriteAllText(executable + ".build.json", JsonUtility.ToJson(new BuildStatus
            {
                success = report.summary.result == BuildResult.Succeeded,
                backend = backend, result = report.summary.result.ToString(),
                totalErrors = report.summary.totalErrors, utc = DateTime.UtcNow.ToString("O")
            }, true));
            if (report.summary.result != BuildResult.Succeeded) throw new Exception("Player build failed: " + report.summary.result);
        }
        [Serializable] sealed class BuildStatus
        {
            public bool success;
            public string backend, result, utc;
            public int totalErrors;
        }
    }
}
