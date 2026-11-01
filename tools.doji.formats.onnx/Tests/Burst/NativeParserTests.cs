using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Doji.ONNX.Burst;
using NUnit.Framework;
using Unity.Collections;

namespace Doji.ONNX.Editor.Tests.Burst
{
    public class NativeParserTests
    {
        internal static void Equal(object expected, object actual, string path = "model")
        {
            if (expected == null || expected is string || expected.GetType().IsValueType)
            { Assert.That(actual, Is.EqualTo(expected), path); return; }
            if (expected is byte[] bytes)
            {
                Assert.That(actual, Is.TypeOf<byte[]>(), path);
                Assert.That(((byte[])actual).AsSpan().SequenceEqual(bytes), Is.True, path);
                return;
            }
            if (expected is IEnumerable list)
            {
                var a = list.Cast<object>().ToArray();
                var b = ((IEnumerable)actual).Cast<object>().ToArray();
                Assert.That(b.Length, Is.EqualTo(a.Length), path);
                for (int i = 0; i < a.Length; i++) Equal(a[i], b[i], path + "[" + i + "]");
                return;
            }
            Assert.That(actual, Is.Not.Null, path);
            foreach (var property in expected.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                Equal(property.GetValue(expected), property.GetValue(actual), path + "." + property.Name);
        }

        static ModelProto Check(byte[] bytes)
        {
            using var input = new NativeArray<byte>(bytes, Allocator.TempJob);
            using var native = NativeOnnxModel.Parse(input, Allocator.TempJob, 1);
            using var stream = new MemoryStream(bytes);
            var actual = native.ToManaged();
            Equal(ModelProto.Deserialize(stream), actual);
            return actual;
        }

        static Wire ModelTensor(Wire tensor) => new Wire().Message(7, new Wire().Message(5, tensor));

        [Test]
        public void NativeParser_ActuallyRunsBurst()
        {
            using var bytes = new NativeArray<byte>(new Wire().Int(1, 12).Bytes, Allocator.TempJob);
            using var model = NativeOnnxModel.Parse(bytes, Allocator.TempJob);
            Assert.That(model.WasBurstCompiled, Is.True, "Benchmark and accelerated tests require Burst compilation enabled.");
            Assert.That(model.ToManaged().IrVersion, Is.EqualTo(12));
        }

        [Test]
        public void BenchmarkDigest_DetectsChangesInsidePayloadsAndNodeMetadata()
        {
            var model = new ModelProto { IrVersion = 12, Graph = new GraphProto() };
            var tensor = new TensorProto { RawData = new byte[100] };
            tensor.FloatData.AddRange(new float[] { 1, 2, 3 });
            tensor.Int64Data.AddRange(new long[] { 1, 2, 3 });
            model.Graph.Initializer.Add(tensor);
            var node = new NodeProto { Name = "node", OpType = "Add" };
            model.Graph.Node.Add(node);
            string original = BenchmarkDigest.Compute(model);
            tensor.RawData[50] = 1;
            Assert.That(BenchmarkDigest.Compute(model), Is.Not.EqualTo(original)); tensor.RawData[50] = 0;
            tensor.FloatData[1] = -2;
            Assert.That(BenchmarkDigest.Compute(model), Is.Not.EqualTo(original)); tensor.FloatData[1] = 2;
            tensor.Int64Data[1] = -2;
            Assert.That(BenchmarkDigest.Compute(model), Is.Not.EqualTo(original)); tensor.Int64Data[1] = 2;
            node.Name = "different";
            Assert.That(BenchmarkDigest.Compute(model), Is.Not.EqualTo(original));
        }

        [Test]
        public void BenchmarkExactComparison_DetectsInteriorChanges()
        {
            byte[] bytes = new Wire().Int(1, 12).Message(7, new Wire()
                .Message(5, new Wire().Data(9, new byte[100]).Data(4, new byte[12]))
                .Message(1, new Wire().String(1, "input").String(2, "output").String(3, "node").String(4, "Neg"))).Bytes;
            var expected = ModelProto.Deserialize(bytes.AsSpan());
            var actual = ModelProto.Deserialize(bytes.AsSpan());
            Assert.DoesNotThrow(() => BenchmarkDigest.AssertEqual(expected, actual));
            actual.Graph.Initializer[0].RawData[50] = 1;
            Assert.Throws<InvalidDataException>(() => BenchmarkDigest.AssertEqual(expected, actual));
            actual.Graph.Initializer[0].RawData[50] = 0;
            actual.Graph.Initializer[0].FloatData[1] = 1;
            Assert.Throws<InvalidDataException>(() => BenchmarkDigest.AssertEqual(expected, actual));
            actual.Graph.Initializer[0].FloatData[1] = 0;
            actual.Graph.Node[0].Input[0] = "changed";
            Assert.Throws<InvalidDataException>(() => BenchmarkDigest.AssertEqual(expected, actual));
        }

        [Test]
        public void EmptyModel_AndManagedConvenienceOverload()
        {
            Check(Array.Empty<byte>());
            Assert.That(NativeOnnxModel.Deserialize(new Wire().Int(1, 12).Bytes).IrVersion, Is.EqualTo(12));
        }

        [Test]
        public void FileLoader_OwnsInput_AndCleansUpMalformedFiles()
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, ModelTensor(new Wire().String(8, "weights").Data(9, new byte[1024 * 1024 + 3])).Bytes);
                using (var model = NativeOnnxModel.Load(path, Allocator.TempJob))
                    Assert.That(model.ToManaged().Graph.Initializer[0].RawData.Length, Is.EqualTo(1024 * 1024 + 3));
                File.WriteAllBytes(path, new byte[] { 58, 127 });
                Assert.Throws<InvalidDataException>(() => { using var model = NativeOnnxModel.Load(path, Allocator.TempJob); });
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void PackedAndUnpackedScalars_PreserveBitsAndOrder()
        {
            var tensor = new Wire().Int(1, 3).Message(1, new Wire().Var(128).Var(ulong.MaxValue))
                .Int(2, 1).Int(5, -123).Message(5, new Wire().Var(0).Var(ulong.MaxValue))
                .Fixed(4, 0x3fc00000, 4).Data(4, BitConverter.GetBytes(-2.5f))
                .Fixed(10, 0x3ff8000000000000, 8).Data(10, BitConverter.GetBytes(-3.5))
                .Int(7, long.MinValue).Message(7, new Wire().Var(1).Var(999999))
                .Int(11, -1).Message(11, new Wire().Var(0).Var(ulong.MaxValue))
                .String(8, "w✓").Data(9, new byte[] { 0, 1, 2, 255 })
                .Data(6, new byte[] { 65 }).Data(6, new byte[] { 66 });
            var model = Check(ModelTensor(tensor).Bytes);
            Assert.That(model.Graph.Initializer[0].Dims, Is.EqualTo(new long[] { 3, 128, -1 }));
        }

        [Test]
        public void UnknownFields_AndKnownWireMismatches_AreSkipped()
        {
            var graph = new Wire().String(2, "before").Int(999, -1)
                .Fixed(1000, 123, 4).Fixed(1001, 456, 8).Data(1002, new byte[] { 0, 255 })
                .Int(5, 123).String(2, "after");
            var result = Check(new Wire().Message(7, graph).Int(1, 12).Bytes);
            Assert.That(result.Graph.Name, Is.EqualTo("after"));
        }

        [Test]
        public void SingularMessagesMerge_AndOneofMessagesMergeOrReset()
        {
            var dim = new Wire().Int(1, -1).String(2, "batch").Int(1, 4);
            var shape = new Wire().Message(1, dim);
            var type = new Wire().Message(1, new Wire().Int(1, 1))
                .Message(1, new Wire().Message(2, shape));
            var input = new Wire().String(1, "x").Message(2, type);
            var model = new Wire().Message(7, new Wire().String(2, "g"))
                .Message(7, new Wire().Message(11, input));
            var result = Check(model.Bytes);
            Assert.That(result.Graph.Input[0].Type.TensorType.Shape.Dim[0].DimValue, Is.EqualTo(4));
            // Tensor -> sequence -> tensor clears the first tensor before merging.
            var reset = new Wire().Message(1, new Wire().Int(1, 7))
                .Message(4, new Wire().Message(1, new Wire()))
                .Message(1, new Wire().Message(2, shape));
            Check(new Wire().Message(7, new Wire().Message(11, new Wire().Message(2, reset))).Bytes);
        }

        [Test]
        public void ZeroCopyPayload_AndPackedReader_AreUsable()
        {
            var wire = ModelTensor(new Wire().Data(9, new byte[] { 3, 4, 5 })
                .Message(1, new Wire().Var(1).Var(128))).Bytes;
            using var input = new NativeArray<byte>(wire, Allocator.TempJob);
            using var model = NativeOnnxModel.Parse(input, Allocator.TempJob);
            int sum = 0;
            foreach (var root in model.Root)
                foreach (var graph in root.Message)
                    foreach (var tensor in graph.Message)
                    {
                        if (tensor.Number == 9)
                        {
                            var payload = tensor.GetBytes();
                            for (int i = 0; i < payload.Length; i++) sum += payload[i];
                        }
                        if (tensor.Number == 1)
                        {
                            var reader = tensor.GetPackedReader();
                            Assert.That(reader.MoveNext(), Is.True); Assert.That(reader.Value, Is.EqualTo(1));
                            Assert.That(reader.MoveNext(), Is.True); Assert.That(reader.Value, Is.EqualTo(128));
                            Assert.That(reader.MoveNext(), Is.False);
                        }
                    }
            Assert.That(sum, Is.EqualTo(12));
        }

        static void Invalid(byte[] bytes)
        {
            using var input = new NativeArray<byte>(bytes, Allocator.TempJob);
            Assert.Throws<InvalidDataException>(() =>
            {
                using var ignored = NativeOnnxModel.Parse(input, Allocator.TempJob, 1);
            });
        }

        [TestCase(new byte[] { 0 })]
        [TestCase(new byte[] { 8, 128 })]
        [TestCase(new byte[] { 8, 255, 255, 255, 255, 255, 255, 255, 255, 255, 2 })]
        [TestCase(new byte[] { 8, 128, 128, 128, 128, 128, 128, 128, 128, 128, 128, 0 })]
        [TestCase(new byte[] { 255, 255, 255, 255, 31 })]
        [TestCase(new byte[] { 11 })]
        [TestCase(new byte[] { 12 })]
        [TestCase(new byte[] { 14 })]
        [TestCase(new byte[] { 15 })]
        [TestCase(new byte[] { 58, 127 })]
        [TestCase(new byte[] { 9, 1, 2, 3 })]
        public void MalformedWire_IsRejected(byte[] bytes) => Invalid(bytes);

        [Test]
        public void NestedAndPackedVarints_CannotReadIntoSibling()
        {
            Invalid(new Wire().Data(7, new byte[] { 8, 128 }).Int(1, 12).Bytes);
            Invalid(ModelTensor(new Wire().Data(1, new byte[] { 128 }).Int(2, 1)).Bytes);
            Invalid(ModelTensor(new Wire().Data(4, new byte[] { 0, 0, 0 })).Bytes);
            Invalid(ModelTensor(new Wire().Data(10, new byte[] { 0, 0, 0, 0 })).Bytes);
            Invalid(new Wire().Data(7, new byte[] { 255 }).Int(1, 12).Bytes);
        }

        [Test]
        public void PackedVarints_AcrossEveryBlockBoundary_AreValidatedAndDecoded()
        {
            for (int prefix = 0; prefix < 16; prefix++)
            {
                var packed = new Wire();
                for (int i = 0; i < prefix; i++) packed.Var(1);
                for (int i = 0; i < 32; i++)
                    packed.Var(ulong.MaxValue).Var(1).Var(16384).Var(128).Var(0);
                Check(ModelTensor(new Wire().Message(7, packed)).Bytes);
                var overflow = new Wire();
                for (int i = 0; i < prefix; i++) overflow.Var(1);
                overflow.Raw(255, 255, 255, 255, 255, 255, 255, 255, 255, 2).Var(1);
                Invalid(ModelTensor(new Wire().Message(7, overflow)).Bytes);
                var unterminated = new Wire();
                for (int i = 0; i < prefix; i++) unterminated.Var(1);
                unterminated.Raw(128, 128, 128, 128, 128, 128, 128, 128, 128, 128, 0);
                Invalid(ModelTensor(new Wire().Message(7, unterminated)).Bytes);
            }
        }

        [Test]
        public void DeepGraph_IsRejectedBeforeStackOverflow()
        {
            var graph = new Wire();
            for (int i = 0; i < 40; i++)
                graph = new Wire().Message(1, new Wire().Message(5, new Wire().Message(6, graph)));
            Invalid(new Wire().Message(7, graph).Bytes);
        }

        [Test]
        public void DeterministicRandomModels_MatchManagedReference()
        {
            var random = new Random(6719);
            for (int sample = 0; sample < 100; sample++)
            {
                var graph = new Wire().String(2, "graph" + sample);
                for (int i = 0; i < 20; i++)
                {
                    var tensor = new Wire().String(8, "t" + i).Int(2, random.Next(-100, 100));
                    var dims = new Wire();
                    for (int n = 0; n < 30; n++) dims.Var(unchecked((ulong)(long)random.Next(-10000, 10000)));
                    tensor.Message(1, dims);
                    var payload = new byte[random.Next(0, 1024)]; random.NextBytes(payload);
                    tensor.Data(9, payload).Int(800, random.Next());
                    graph.Message(5, tensor);
                    graph.Message(1, new Wire().String(1, "in").String(2, "out").String(4, "Add")
                        .Message(5, new Wire().String(1, "alpha").Fixed(2, (uint)random.Next(), 4).Int(20, 1)));
                }
                Check(new Wire().Int(1, 12).Message(7, graph).Bytes);
            }
        }

        [Test]
        public void OfficialParserCorpus_MatchesManagedReference()
        {
            string directory = Path.GetFullPath(Path.Combine("Logs", "Conformance"));
            if (!Directory.Exists(directory)) Assert.Ignore("Generate the optional official corpus with tooling/conformance first.");
            string[] files = Directory.GetFiles(directory, "official-*.onnx");
            Assert.That(files.Length, Is.GreaterThanOrEqualTo(128));
            foreach (string file in files) Check(File.ReadAllBytes(file));
        }
    }
}
