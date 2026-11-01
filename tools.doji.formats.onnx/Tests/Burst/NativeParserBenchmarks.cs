using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Doji.ONNX.Burst;
using Unity.Collections;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Doji.ONNX.Editor.Tests.Burst
{
    /// <summary>Reproducible CPU benchmarks. Input generation and file I/O are outside parser timings.</summary>
    public static class NativeParserBenchmarks
    {
        [Serializable]
        public sealed class Measurement
        {
            public string workload, operation, digest;
            public long fileBytes, managedAllocationBytes;
            public int fields, iterations;
            public double medianMilliseconds, minMilliseconds, maxMilliseconds, gigabytesPerSecond;
            public bool payloadBytesSkipped, includesFileRead, includesNativeInputCopy;
            public bool burstCompiled;
        }
        [Serializable]
        public sealed class Report
        {
            public bool success;
            public string utc, unity, cpu, backend, note;
            public bool safetyChecks;
            public List<Measurement> measurements = new List<Measurement>();
        }

        // CLI: -executeMethod Doji.ONNX.Editor.Tests.Burst.NativeParserBenchmarks.Run
        // Optional env: DOJI_ONNX_BENCHMARK_MIB (default 512), DOJI_ONNX_BENCHMARK_ITERATIONS (default 5).
#if UNITY_EDITOR
        [MenuItem("Tools/ONNX/Benchmark native parser")]
#endif
        public static void Run()
        {
            string directory = Path.GetFullPath(Environment.GetEnvironmentVariable("DOJI_ONNX_BENCHMARK_DIRECTORY") ?? Path.Combine("Logs", "OnnxBenchmarks"));
            Directory.CreateDirectory(directory);
            string output = Path.Combine(directory, "results-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".json");
            var report = new Report
            {
                utc = DateTime.UtcNow.ToString("O"), unity = Application.unityVersion,
                cpu = SystemInfo.processorType,
                note = "Warm medians. Every fixture tensor byte/value, node and fixture metadata is compared bitwise with the full reference outside timing; digest is the reference SHA-256. Resident operations exclude input preparation. Byte[] native entry includes its input copy. File operations include cached file reads, input preparation, parsing and full managed output. Index/range-only rows omit output consumption/disposal; raw/fixed payloads are skipped and GB/s is -1. First compilation and explicit pre-iteration GC are excluded. Allocation count -1 means unavailable."
            };
#if ENABLE_IL2CPP
            report.backend = "IL2CPP player";
#elif UNITY_EDITOR
            report.backend = "Mono Editor";
#else
            report.backend = "Mono player";
#endif
#if ENABLE_UNITY_COLLECTIONS_CHECKS
            report.safetyChecks = true;
#endif
            try
            {
                int mib = Env("DOJI_ONNX_BENCHMARK_MIB", 512, 1, 1024);
                int iterations = Env("DOJI_ONNX_BENCHMARK_ITERATIONS", 5, 1, 25);
                // Large, actual .onnx file. Use 1 MiB tensors so generation never
                // constructs another full-sized model in a temporary stream.
                string raw = Generate(directory, "raw", mib, 9);
                Measure(report, raw, "raw tensors", iterations);
                string floats = Generate(directory, "floats", Math.Max(1, mib / 4), 4);
                Measure(report, floats, "packed float tensors", iterations);
                string varints = Generate(directory, "varints", Math.Max(1, mib / 8), 7);
                Measure(report, varints, "packed varint tensors", iterations);
                string nodes = GenerateNodes(directory, Math.Max(1000, mib * 400));
                Measure(report, nodes, "small graph fields", iterations);
                report.success = true;
            }
            finally
            {
                File.WriteAllText(output, JsonUtility.ToJson(report, true));
                Debug.Log("ONNX benchmark report: " + output);
            }
        }

        static int Env(string name, int fallback, int min, int max)
        {
            string value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(value)) return fallback;
            if (!int.TryParse(value, out int result) || result < min || result > max)
                throw new ArgumentOutOfRangeException(name);
            return result;
        }

        static string Generate(string directory, string name, int mib, int tensorField)
        {
            var payload = new byte[1024 * 1024];
            int elementCount = payload.Length / 4;
            if (tensorField == 9)
                new System.Random(6719).NextBytes(payload);
            else if (tensorField == 4)
            {
                byte[] value = BitConverter.GetBytes(1.25f);
                for (int i = 0; i < payload.Length; i += 4) Buffer.BlockCopy(value, 0, payload, i, 4);
            }
            else
            {
                // Mix the one-byte fast path with two-byte varints, ten-byte negative
                // values and uint64 maxima. Never split a value at the packed boundary.
                var values = new Wire();
                for (int i = 0; i < 1024 * 128; i++) values.Var((ulong)(i % 127));
                for (int i = 0; i < 1024 * 16; i++) values.Var((ulong)(128 + i));
                for (int i = 0; i < 1024; i++) values.Var(ulong.MaxValue);
                payload = values.Bytes;
                elementCount = 1024 * (128 + 16 + 1);
            }
            int dataType = tensorField == 7 ? 7 : 1;
            byte[] tensorHeader = TensorHeader("weights_000000");
            int tensorLength = tensorHeader.Length + payload.Length;
            byte[] entryHeader = new Wire().Tag(5, 2).Var((ulong)tensorLength).Bytes;
            int count = Math.Max(1, (int)((long)mib * 1024 * 1024 / (tensorLength + entryHeader.Length)));
            byte[] graphHeader = new Wire().String(2, "synthetic-" + name)
                .Message(1, new Wire().String(1, "weights_000000").String(2, "output").String(4, "Identity"))
                .Message(12, ValueInfo("output", dataType, elementCount)).Bytes;
            long graphSize = graphHeader.Length + (long)(tensorLength + entryHeader.Length) * count;
            byte[] header = new Wire().Int(1, 12).String(2, "doji-native-benchmark")
                .Message(8, new Wire().Int(2, 21)).Tag(7, 2).Var((ulong)graphSize).Bytes;
            string path = Path.Combine(directory, name + ".onnx");
            using var stream = File.Create(path);
            stream.Write(header, 0, header.Length);
            stream.Write(graphHeader, 0, graphHeader.Length);
            for (int i = 0; i < count; i++)
            {
                tensorHeader = TensorHeader("weights_" + i.ToString("D6"));
                stream.Write(entryHeader, 0, entryHeader.Length);
                stream.Write(tensorHeader, 0, tensorHeader.Length);
                stream.Write(payload, 0, payload.Length);
            }
            return path;

            byte[] TensorHeader(string tensorName) => new Wire().Int(1, elementCount)
                .Int(2, dataType).String(8, tensorName).Tag(tensorField, 2).Var((ulong)payload.Length).Bytes;
        }

        static Wire ValueInfo(string name, int dataType, int elements) => new Wire().String(1, name)
            .Message(2, new Wire().Message(1, new Wire().Int(1, dataType)
                .Message(2, new Wire().Message(1, new Wire().Int(1, elements)))));

        static string GenerateNodes(string directory, int count)
        {
            byte[] entry = Node(0);
            byte[] graphHeader = new Wire().String(2, "synthetic-nodes")
                .Message(11, ValueInfo("v000000", 1, 1))
                .Message(12, ValueInfo("v" + count.ToString("D6"), 1, 1)).Bytes;
            byte[] header = new Wire().Int(1, 12).Message(8, new Wire().Int(2, 21))
                .Tag(7, 2).Var((ulong)entry.Length * (ulong)count + (ulong)graphHeader.Length).Bytes;
            string path = Path.Combine(directory, "nodes.onnx");
            using var stream = File.Create(path);
            stream.Write(header, 0, header.Length);
            stream.Write(graphHeader, 0, graphHeader.Length);
            for (int i = 0; i < count; i++)
            {
                entry = Node(i);
                stream.Write(entry, 0, entry.Length);
            }
            return path;

            byte[] Node(int i) => new Wire().Message(1, new Wire()
                .String(1, "v" + i.ToString("D6")).String(2, "v" + (i + 1).ToString("D6"))
                .String(3, "n" + i.ToString("D6")).String(4, "LeakyRelu")
                .Message(5, new Wire().String(1, "alpha").Fixed(2, 0x3dcccccd, 4).Int(20, 1))).Bytes;
        }

        static void Measure(Report report, string file, string workload, int iterations)
        {
            byte[] bytes = File.ReadAllBytes(file);
            using var input = new NativeArray<byte>(bytes, Allocator.Persistent);
            using (var probe = NativeOnnxModel.Parse(input, Allocator.Persistent))
                if (!probe.WasBurstCompiled) throw new InvalidOperationException("Burst was not used.");
            ModelProto expectedModel;
            using (var stream = new MemoryStream(bytes, false)) expectedModel = ModelProto.Deserialize(stream);
            string expected = BenchmarkDigest.Compute(expectedModel);
            var operations = new List<string> { "stream reference", "span managed", "span tensor ranges", "native index", "native to managed", "native byte[] to managed" };
            if (workload == "raw tensors")
                operations.AddRange(new[] { "stream file to managed", "span file to managed", "native file to managed" });
            foreach (string operation in operations)
            {
                string digest = null;
                // Warm every entry point, including Burst compilation, before measuring.
                Execute(operation, out _, out _, out _);
                var times = new double[iterations];
                long allocated = 0;
                int fields = 0;
                bool burst = false;
                for (int run = 0; run < iterations; run++)
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    times[run] = Execute(operation, out fields, out burst, out long allocation);
                    if (allocation < 0) allocated = -1;
                    else if (allocated >= 0) allocated += allocation;
                }
                Array.Sort(times);
                bool skips = (operation == "native index" || operation == "span tensor ranges") &&
                    (workload == "raw tensors" || workload == "packed float tensors");
                double median = times[times.Length / 2];
                var measurement = new Measurement
                {
                    workload = workload, operation = operation, fileBytes = bytes.LongLength,
                    fields = fields, iterations = iterations, medianMilliseconds = median,
                    minMilliseconds = times[0], maxMilliseconds = times[times.Length - 1],
                    gigabytesPerSecond = skips ? -1 : bytes.LongLength / (median * 1000000.0),
                    payloadBytesSkipped = skips, includesFileRead = operation.Contains("file"),
                    includesNativeInputCopy = operation == "native byte[] to managed",
                    managedAllocationBytes = allocated < 0 ? -1 : allocated / iterations, digest = digest,
                    burstCompiled = burst
                };
                report.measurements.Add(measurement);
                Debug.Log(JsonUtility.ToJson(measurement));

                double Execute(string mode, out int count, out bool compiled, out long allocation)
                {
                    ModelProto result = null;
                    OnnxModelData deferred = null;
                    NativeOnnxModel native = default;
                    bool hasIndex = false;
                    count = 0; compiled = false;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    var stopwatch = Stopwatch.StartNew();
                    try
                    {
                        switch (mode)
                        {
                            case "stream reference":
                                using (var stream = new MemoryStream(bytes, false)) result = ModelProto.Deserialize(stream);
                                break;
                            case "span managed": result = ModelProto.Deserialize(bytes.AsSpan()); break;
                            case "span tensor ranges": deferred = OnnxModelData.Parse(bytes); break;
                            case "native byte[] to managed": result = NativeOnnxModel.Deserialize(bytes); compiled = true; break;
                            case "stream file to managed":
                                using (var stream = File.OpenRead(file)) result = ModelProto.Deserialize(stream);
                                break;
                            case "span file to managed": result = ModelProto.Load(file); break;
                            case "native file to managed":
                                native = NativeOnnxModel.Load(file, Allocator.Persistent); hasIndex = true;
                                goto case "materialize";
                            case "native index":
                            case "native to managed":
                                native = NativeOnnxModel.Parse(input, Allocator.Persistent); hasIndex = true;
                                goto case "materialize";
                            case "materialize":
                                compiled = native.WasBurstCompiled; count = native.FieldCount;
                                if (!compiled) throw new InvalidOperationException("Burst was not used.");
                                if (mode != "native index")
                                {
                                    result = native.ToManaged(); native.Dispose(); hasIndex = false;
                                }
                                break;
                            default: throw new ArgumentException(mode);
                        }
                        stopwatch.Stop();
                        allocation = GC.GetAllocatedBytesForCurrentThread() - before;
                        if (allocation == 0) allocation = -1;
                        // Full content validation deliberately happens after both counters stop.
                        if (deferred != null) result = MaterializeForValidation(deferred);
                        else if (result == null) result = native.ToManaged();
                        BenchmarkDigest.AssertEqual(expectedModel, result);
                        digest = expected;
                        return stopwatch.Elapsed.TotalMilliseconds;
                    }
                    finally { if (hasIndex) native.Dispose(); }
                }
            }
        }

        static ModelProto MaterializeForValidation(OnnxModelData data)
        {
            foreach (var tensor in data.Tensors)
            {
                var writer = new Wire();
                for (int i = 0; i < tensor.Payloads.Count; i++)
                {
                    var range = tensor.Payloads[i];
                    var payload = tensor.GetEncodedPayload(i);
                    writer.Tag(range.FieldNumber, range.WireType);
                    if (range.WireType == 2) writer.Var((ulong)payload.Length);
                    writer.Raw(payload.ToArray());
                }
                var decoded = TensorProto.Deserialize(writer.Bytes.AsSpan());
                tensor.Metadata.RawData = decoded.RawData;
                tensor.Metadata.FloatData.AddRange(decoded.FloatData);
                tensor.Metadata.Int32Data.AddRange(decoded.Int32Data);
                tensor.Metadata.Int64Data.AddRange(decoded.Int64Data);
                tensor.Metadata.DoubleData.AddRange(decoded.DoubleData);
                tensor.Metadata.Uint64Data.AddRange(decoded.Uint64Data);
                tensor.Metadata.StringData.AddRange(decoded.StringData);
            }
            return data.Model;
        }
    }
}
