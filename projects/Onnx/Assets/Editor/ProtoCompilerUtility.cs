using System.Diagnostics;
using System.IO;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace Doji.Protobuf
{
    /// <summary>
    /// Regenerates <c>Onnx.cs</c>, <c>OnnxSpan.cs</c> and the Burst package's <c>OnnxNative.cs</c> from <c>onnx/onnx.proto3</c>.
    /// Needs <c>protoc</c> on the PATH and a Release build of <c>protoc-gen-unity</c>.
    /// </summary>
    public static class ProtoCompilerUtility
    {
        const string Protoc = "protoc";

        // Paths relative to the repository root; the generator emits these names.
        static readonly string[] GeneratedFiles =
        {
            "tools.doji.formats.onnx/Runtime/Onnx.cs",
            "tools.doji.formats.onnx/Runtime/OnnxSpan.cs",
            "tools.doji.formats.onnx.burst/Runtime/OnnxNative.cs",
        };

        [MenuItem("Tools/Compile onnx.proto3")]
        public static void RunPlugin()
        {
            string repositoryRoot = Path.GetFullPath(Path.Combine("..", ".."));
            string plugin = Path.Combine(repositoryRoot, "protoc-gen-unity", "bin", "Release", "net8.0", "protoc-gen-unity.exe");
            string protoFile = Path.Combine(repositoryRoot, "onnx", "onnx.proto3");
            string outputDir = Path.GetFullPath(Path.Combine("Temp", "protoc-gen-unity"));

            if (!File.Exists(plugin))
            {
                Debug.LogError($"Generator not found: {plugin}. Run 'dotnet build -c Release' in protoc-gen-unity first.");
                return;
            }

            Directory.CreateDirectory(outputDir);

            var startInfo = new ProcessStartInfo
            {
                FileName = Protoc,
                Arguments = $"--plugin=protoc-gen-unity=\"{plugin}\" " +
                            $"--unity_out=\"{outputDir}\" " +
                            $"-I \"{Path.GetDirectoryName(protoFile)}\" " +
                            $"\"{protoFile}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                UseShellExecute = false,
            };

            string stdOut;
            string stdErr;
            int exitCode;
            try
            {
                using var process = Process.Start(startInfo);

                // Read both pipes before waiting: a full pipe buffer would block protoc forever.
                var stdErrTask = process.StandardError.ReadToEndAsync();
                stdOut = process.StandardOutput.ReadToEnd();
                stdErr = stdErrTask.Result;
                process.WaitForExit();
                exitCode = process.ExitCode;
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                Debug.LogError($"Could not start '{Protoc}'. Is it on the PATH? {e.Message}");
                return;
            }

            if (!string.IsNullOrEmpty(stdOut))
                Debug.Log(stdOut);

            if (exitCode != 0)
            {
                Debug.LogError($"protoc failed with exit code {exitCode}:\n{stdErr}");
                return;
            }

            if (!string.IsNullOrEmpty(stdErr))
                Debug.LogWarning(stdErr);

            foreach (string file in GeneratedFiles)
            {
                string source = Path.Combine(outputDir, file);
                if (!File.Exists(source))
                {
                    Debug.LogError("protoc did not write " + source);
                    return;
                }
            }

            foreach (string file in GeneratedFiles)
                File.Copy(Path.Combine(outputDir, file), Path.Combine(repositoryRoot, file), true);
            AssetDatabase.Refresh();
            Debug.Log("Regenerated " + string.Join(", ", GeneratedFiles));
        }
    }
}
