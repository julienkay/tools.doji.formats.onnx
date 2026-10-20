using System.Diagnostics;
using System.IO;
using UnityEditor;

namespace Doji.Protobuf {

    public static class ProtoCompilerUtility {

        [MenuItem("Tools/Compile onnx.proto3")]
        public static void RunPlugin() {
            string protoc = "protoc.exe";
            string plugin = Path.GetFullPath(Path.Combine("..", "..", "protoc-gen-unity/bin/Release/net8.0/protoc-gen-unity.exe"));
            string protoFile = Path.GetFullPath(Path.Combine("..", "..", "onnx", "onnx.proto3"));
            string protoPath = Path.GetDirectoryName(protoFile);
            string outputDir = "Temp";

            var args = $"--plugin=protoc-gen-unity=\"{plugin}\" " +
                       $"--unity_out=\"{outputDir}\" " +
                       $"-I \"{protoPath}\" " +
                       $"\"{protoFile}\"";

            var psi = new ProcessStartInfo {
                FileName = protoc,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                UseShellExecute = false,
            };

            using (var process = Process.Start(psi)) {
                process.WaitForExit();
                string stdOut = process.StandardOutput.ReadToEnd();
                if (!string.IsNullOrEmpty(stdOut)) {
                    UnityEngine.Debug.Log(stdOut);
                }
                string stdErr = process.StandardError.ReadToEnd();
                if (!string.IsNullOrEmpty(stdErr)) {
                    UnityEngine.Debug.LogError(process.StandardError.ReadToEnd());
                }
            }

            string sourcePath = Path.Combine(outputDir, "Onnx.cs");
            string targetPath = Path.Combine("Packages", "tools.doji.formats.onnx", "Runtime", "Onnx.cs");
            if (!File.Exists(sourcePath)) {
                UnityEngine.Debug.LogError("Source file not found: " + sourcePath);
                return;
            }
            File.Copy(sourcePath, targetPath, true);
            AssetDatabase.Refresh();

            AssetDatabase.Refresh();
        }
    }
}