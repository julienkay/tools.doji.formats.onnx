using System;
using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;

namespace Doji.ONNX.Editor.Tests
{
    public class SpanParserTests
    {
        internal static void Equal(object expected, object actual)
        {
            if (expected == null || expected is string || expected.GetType().IsValueType)
            { Assert.That(actual, Is.EqualTo(expected)); return; }
            Assert.That(actual, Is.Not.Null);
            if (expected is byte[] bytes) { Assert.That(((byte[])actual).AsSpan().SequenceEqual(bytes), Is.True); return; }
            if (expected is IEnumerable sequence)
            {
                var other = ((IEnumerable)actual).GetEnumerator();
                foreach (object item in sequence) { Assert.That(other.MoveNext(), Is.True); Equal(item, other.Current); }
                Assert.That(other.MoveNext(), Is.False); return;
            }
            foreach (var property in expected.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                Equal(property.GetValue(expected), property.GetValue(actual));
        }

        static ModelProto Check(ProtoWriter writer)
        {
            byte[] bytes = writer.ToArray();
            using var stream = new MemoryStream(bytes);
            var result = ModelProto.Deserialize(bytes.AsSpan());
            Equal(ModelProto.Deserialize(stream), result);
            return result;
        }
        static ProtoWriter Tensor(ProtoWriter tensor) => new ProtoWriter().Message(7, new ProtoWriter().Message(5, tensor));

        [Test]
        public void PackedAndUnpackedValues_MatchStreamReference()
        {
            var tensor = new ProtoWriter().Int64(1, 5).Message(1, new ProtoWriter().RawVarint(128).RawVarint(ulong.MaxValue))
                .Int32(2, 1).Float(4, 1.25f).Message(4, new ProtoWriter().RawFloat(-2.5f).RawFloat(0))
                .Int32(5, -123).Message(5, new ProtoWriter().RawInt32(-1).RawInt32(0))
                .Int64(7, long.MinValue).Message(7, new ProtoWriter().RawVarint(ulong.MaxValue).RawVarint(128))
                .Double(10, 3.5).Message(10, new ProtoWriter().RawDouble(-7.25))
                .Varint(11, ulong.MaxValue).Message(11, new ProtoWriter().RawVarint(123))
                .String(8, "weights-✓").Bytes(9, new byte[] { 0, 1, 255 })
                .Bytes(6, new byte[] { 65 }).Bytes(6, new byte[] { 66 });
            Check(Tensor(tensor));
        }

        [Test]
        public void NestedMergesOneofsAndUnknownFields_MatchReference()
        {
            var dimension = new ProtoWriter().Int64(1, -1).String(2, "batch").Int64(1, 4);
            var type = new ProtoWriter().Message(1, new ProtoWriter().Int32(1, 1))
                .Message(1, new ProtoWriter().Message(2, new ProtoWriter().Message(1, dimension)))
                .Message(4, new ProtoWriter()).Message(1, new ProtoWriter().Int32(1, 7));
            var graph = new ProtoWriter().String(2, "before").Int32(999, -1)
                .Fixed32(1000, 1).Fixed64(1001, 2).Bytes(1002, new byte[] { 255, 0 })
                .Int32(5, 123).Message(11, new ProtoWriter().String(1, "input").Message(2, type));
            var result = Check(new ProtoWriter().Message(7, graph).Message(7, new ProtoWriter().String(2, "after")));
            Assert.That(result.Graph.Name, Is.EqualTo("after"));
            Assert.That(result.Graph.Input[0].Type.TensorType.ElemType, Is.EqualTo(7));
        }

        [Test]
        public void StringDecodingAndSlicedInput_DoNotReadOutsideSlice()
        {
            byte[] model = new ProtoWriter().String(2, "").Bytes(3, new byte[] { 0xff, 0xc0 }).ToArray();
            var padded = new byte[model.Length + 8];
            Array.Fill(padded, (byte)255); model.CopyTo(padded, 3);
            var result = ModelProto.Deserialize(padded.AsSpan(3, model.Length));
            using var stream = new MemoryStream(model);
            Equal(ModelProto.Deserialize(stream), result);
        }

        [Test]
        public void FixedWidthBulkCopy_PreservesFloatBits()
        {
            uint[] bits = { 0, 0x80000000, 0x7f800000, 0xff800000, 0x7fc01234, 1 };
            var values = new ProtoWriter();
            foreach (uint value in bits) values.RawFixed32(value);
            var result = ModelProto.Deserialize(Tensor(new ProtoWriter().Message(4, values)).ToArray().AsSpan());
            for (int i = 0; i < bits.Length; i++)
                Assert.That(unchecked((uint)BitConverter.SingleToInt32Bits(result.Graph.Initializer[0].FloatData[i])), Is.EqualTo(bits[i]));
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
        public void MalformedWire_IsRejected(byte[] bytes) => Assert.Throws<InvalidDataException>(() => ModelProto.Deserialize(bytes.AsSpan()));

        [Test]
        public void PackedValuesAndNestedMessages_CannotConsumeSiblingBytes()
        {
            foreach (byte[] bytes in new[] {
                new ProtoWriter().Bytes(7, new byte[] { 8, 128 }).Int64(1, 12).ToArray(),
                Tensor(new ProtoWriter().Bytes(1, new byte[] { 128 }).Int32(2, 1)).ToArray(),
                Tensor(new ProtoWriter().Bytes(4, new byte[] { 0, 0, 0 })).ToArray(),
                Tensor(new ProtoWriter().Bytes(10, new byte[] { 0, 0, 0, 0 })).ToArray()
            }) Assert.Throws<InvalidDataException>(() => ModelProto.Deserialize(bytes.AsSpan()));
        }

        [Test]
        public void DepthLimit_IsEnforcedBeforeRecursing()
        {
            var graph = new ProtoWriter();
            for (int i = 0; i < 40; i++) graph = new ProtoWriter().Message(1, new ProtoWriter().Message(5, new ProtoWriter().Message(6, graph)));
            byte[] bytes = new ProtoWriter().Message(7, graph).ToArray();
            Assert.Throws<InvalidDataException>(() => ModelProto.Deserialize(bytes.AsSpan()));
            Assert.DoesNotThrow(() => ModelProto.Deserialize(bytes.AsSpan(), 150));
        }

        [Test]
        public void OfficialCorpus_MatchesVerifiedReference()
        {
            string directory = Path.GetFullPath(Path.Combine("Logs", "Conformance"));
            if (!Directory.Exists(directory)) Assert.Ignore("Generate tooling/conformance corpus first.");
            string[] files = Directory.GetFiles(directory, "official-*.onnx");
            Assert.That(files.Length, Is.GreaterThanOrEqualTo(128));
            foreach (string file in files)
            {
                byte[] bytes = File.ReadAllBytes(file);
                using var stream = new MemoryStream(bytes);
                Equal(ModelProto.Deserialize(stream), ModelProto.Deserialize(bytes.AsSpan()));
            }
        }
    }
}
