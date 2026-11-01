using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Doji.ONNX.Editor.Tests
{
    public class TensorRangeTests
    {
        static byte[] Model(ProtoWriter tensor) => new ProtoWriter().Message(7, new ProtoWriter().Message(5, tensor)).ToArray();

        static OnnxTensorData Single(ProtoWriter tensor) => OnnxModelData.Parse(Model(tensor)).Tensors[0];

        static byte[] Decode(OnnxTensorData tensor)
        {
            var bytes = new byte[tensor.DecodedByteLength];
            tensor.DecodeTo(bytes);
            return bytes;
        }

        static byte[] Floats(params float[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

        // Re-encodes captured payloads so the reference parser can check them.
        static TensorProto Reencode(OnnxTensorData tensor)
        {
            var writer = new ProtoWriter();
            for (int i = 0; i < tensor.Payloads.Count; i++)
            {
                var range = tensor.Payloads[i];
                writer.Tag(range.FieldNumber, range.WireType);
                byte[] payload = tensor.GetEncodedPayload(i).ToArray();
                if (range.WireType == 2) writer.RawVarint((ulong)payload.Length);
                writer.RawBytes(payload);
            }
            return TensorProto.Deserialize(writer.ToArray().AsSpan());
        }

        [Test]
        public void RawPayload_BorrowsInput_WithMetadataAfterPayload()
        {
            byte[] bytes = Model(new ProtoWriter().Bytes(9, new byte[] { 1, 2, 3 })
                .String(8, "after-payload").Int32(2, 2).Int64(1, 3));
            var result = OnnxModelData.Parse(bytes);
            Assert.That(result.Tensors.Count, Is.EqualTo(1));
            var tensor = result.Tensors[0];
            Assert.That(tensor.Metadata, Is.SameAs(result.Model.Graph.Initializer[0]));
            Assert.That(tensor.Metadata.Name, Is.EqualTo("after-payload"));
            Assert.That(tensor.Metadata.RawData, Is.Null);
            Assert.That(tensor.TryGetRawBytes(out var segment), Is.True);
            Assert.That(segment.Array, Is.SameAs(bytes));
            Assert.That(segment.Offset, Is.EqualTo(tensor.Payloads[0].Offset));
            Assert.That(segment.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(Decode(tensor), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }

        [Test]
        public void TryGetData_FindsInitializersAndAttributeTensors()
        {
            var node = new ProtoWriter().String(4, "Constant")
                .Message(5, new ProtoWriter().String(1, "value").Message(5, new ProtoWriter().Int32(2, 1).Float(4, 2)));
            byte[] model = new ProtoWriter().Message(7, new ProtoWriter()
                .Message(1, node)
                .Message(5, new ProtoWriter().String(8, "empty").Int32(2, 1))).ToArray();
            var result = OnnxModelData.Parse(model);
            var graph = result.Model.Graph;
            Assert.That(result.TryGetData(graph.Node[0].Attribute[0].T, out var value), Is.True);
            Assert.That(Decode(value), Is.EqualTo(Floats(2)));
            Assert.That(result.TryGetData(graph.Initializer[0], out var empty), Is.True);
            Assert.That(empty.DecodedByteLength, Is.Zero);
            Assert.That(empty.TryGetRawBytes(out _), Is.False);
            Assert.That(result.TryGetData(new TensorProto(), out _), Is.False);
        }

        [Test]
        public void PackedAndUnpackedRanges_KeepEncodingAndOrder()
        {
            var tensor = Single(new ProtoWriter().Float(4, 1.25f)
                .Message(4, new ProtoWriter().RawFloat(-2.5f).RawFloat(7))
                .Int64(7, -1).Message(7, new ProtoWriter().RawVarint(128).RawVarint(123))
                .Int32(5, -123).Double(10, 1.5).Varint(11, ulong.MaxValue)
                .Bytes(6, new byte[] { 65 }).Bytes(6, new byte[] { 66 }));
            var reencoded = Reencode(tensor);
            Assert.That(reencoded.FloatData, Is.EqualTo(new float[] { 1.25f, -2.5f, 7 }));
            Assert.That(reencoded.Int64Data, Is.EqualTo(new long[] { -1, 128, 123 }));
            Assert.That(reencoded.Int32Data, Is.EqualTo(new int[] { -123 }));
            Assert.That(reencoded.DoubleData, Is.EqualTo(new double[] { 1.5 }));
            Assert.That(reencoded.Uint64Data, Is.EqualTo(new ulong[] { ulong.MaxValue }));
            Assert.That(reencoded.StringData.Count, Is.EqualTo(2));
            Assert.That(tensor.Metadata.FloatData, Is.Empty);
            // A tensor that stores data in several fields is invalid ONNX.
            Assert.Throws<InvalidDataException>(() => _ = tensor.DecodedByteLength);
        }

        [Test]
        public void DecodeTo_JoinsPackedAndUnpackedFloats()
        {
            var tensor = Single(new ProtoWriter().Int32(2, 1).Float(4, 1.25f)
                .Message(4, new ProtoWriter().RawFloat(-2.5f).RawFloat(7)));
            Assert.That(tensor.DecodedByteLength, Is.EqualTo(12));
            Assert.That(Decode(tensor), Is.EqualTo(Floats(1.25f, -2.5f, 7)));
            Assert.That(tensor.TryGetRawBytes(out _), Is.False);
        }

        [Test]
        public void EmptyPackedRuns_HoldNoValues()
        {
            byte[] raw = Floats(1.5f, -2);
            var rawWithEmptyPacked = Single(new ProtoWriter().Int32(2, 1).Bytes(9, raw)
                .Bytes(4, Array.Empty<byte>()).Bytes(7, Array.Empty<byte>()));
            Assert.That(rawWithEmptyPacked.TryGetRawBytes(out var segment), Is.True);
            Assert.That(segment.ToArray(), Is.EqualTo(raw));
            Assert.That(Decode(rawWithEmptyPacked), Is.EqualTo(raw));

            // Empty raw_data equals an unset field, so float_data stays the only storage.
            var floatsWithEmptyRaw = Single(new ProtoWriter().Int32(2, 1).Float(4, 3)
                .Bytes(9, raw).Bytes(9, Array.Empty<byte>()));
            Assert.That(Decode(floatsWithEmptyRaw), Is.EqualTo(Floats(3)));

            // An empty string is still one string_data element.
            var strings = Single(new ProtoWriter().Int32(2, 8).Bytes(6, Array.Empty<byte>()).Bytes(6, new byte[] { 65 }));
            Assert.That(Reencode(strings).StringData.Count, Is.EqualTo(2));
        }

        [Test]
        public void DecodeTo_NarrowsInt32DataToTheElementSize()
        {
            var int8 = Single(new ProtoWriter().Int32(2, 3).Message(5, new ProtoWriter().RawInt32(-1).RawInt32(5)).Int32(5, -128));
            Assert.That(Decode(int8), Is.EqualTo(new byte[] { 0xFF, 5, 0x80 }));
            var half = Single(new ProtoWriter().Int32(2, 10).Message(5, new ProtoWriter().RawInt32(0x3C00).RawInt32(0xC000)));
            Assert.That(Decode(half), Is.EqualTo(new byte[] { 0x00, 0x3C, 0x00, 0xC0 }));
            var int32 = Single(new ProtoWriter().Int32(2, 6).Int32(5, -2));
            Assert.That(Decode(int32), Is.EqualTo(BitConverter.GetBytes(-2)));
            // Each int32 holds one byte with two 4-bit values.
            var int4 = Single(new ProtoWriter().Int32(2, 22).Int32(5, 0x7F));
            Assert.That(Decode(int4), Is.EqualTo(new byte[] { 0x7F }));
        }

        [Test]
        public void DecodeTo_WritesWideIntegersAndDoubles()
        {
            var int64 = Single(new ProtoWriter().Int32(2, 7).Message(7, new ProtoWriter().RawVarint(unchecked((ulong)-3L)).RawVarint(300)));
            Assert.That(Decode(int64), Is.EqualTo(MemoryMarshal.AsBytes(new long[] { -3, 300 }.AsSpan()).ToArray()));
            var uint32 = Single(new ProtoWriter().Int32(2, 12).Varint(11, uint.MaxValue));
            Assert.That(Decode(uint32), Is.EqualTo(BitConverter.GetBytes(uint.MaxValue)));
            var uint64 = Single(new ProtoWriter().Int32(2, 13).Varint(11, ulong.MaxValue));
            Assert.That(Decode(uint64), Is.EqualTo(BitConverter.GetBytes(ulong.MaxValue)));
            var complex = Single(new ProtoWriter().Int32(2, 15).Message(10, new ProtoWriter().RawDouble(1).RawDouble(-2)));
            Assert.That(Decode(complex), Is.EqualTo(MemoryMarshal.AsBytes(new double[] { 1, -2 }.AsSpan()).ToArray()));
        }

        [Test]
        public void DecodeTo_RejectsWrongDestinationsTypesAndStrings()
        {
            var floats = Single(new ProtoWriter().Int32(2, 1).Float(4, 1));
            Assert.Throws<ArgumentException>(() => floats.DecodeTo(new byte[3]));
            Assert.Throws<ArgumentException>(() => floats.DecodeTo(new byte[5]));
            var mismatch = Single(new ProtoWriter().Int32(2, 7).Float(4, 1));
            Assert.Throws<InvalidDataException>(() => _ = mismatch.DecodedByteLength);
            var strings = Single(new ProtoWriter().Int32(2, 8).Bytes(6, new byte[] { 65 }));
            Assert.Throws<NotSupportedException>(() => _ = strings.DecodedByteLength);
        }

        [Test]
        public void SingularTensorMerges_RawLastWins_AndRepeatedPayloadsAppend()
        {
            var attribute = new ProtoWriter().Message(5, new ProtoWriter().Bytes(9, new byte[] { 1 }).Int64(1, 1).Float(4, 2))
                .Message(5, new ProtoWriter().Bytes(9, new byte[] { 3, 4 }).Int64(1, 2).Float(4, 5));
            byte[] model = new ProtoWriter().Message(7, new ProtoWriter().Message(1, new ProtoWriter().Message(5, attribute))).ToArray();
            var result = OnnxModelData.Parse(model);
            Assert.That(result.Tensors.Count, Is.EqualTo(1));
            Assert.That(result.Tensors[0].Metadata.Dims, Is.EqualTo(new long[] { 1, 2 }));
            var parsed = Reencode(result.Tensors[0]);
            Assert.That(parsed.RawData, Is.EqualTo(new byte[] { 3, 4 }));
            Assert.That(parsed.FloatData, Is.EqualTo(new float[] { 2, 5 }));
        }

        [Test]
        public void UnknownAndMismatchedFields_AreNotCaptured()
        {
            var tensor = Single(new ProtoWriter().Int64(9, 5).Bytes(999, new byte[] { 255 }).String(8, "tensor"));
            Assert.That(tensor.Payloads, Is.Empty);
            Assert.That(tensor.Metadata.Name, Is.EqualTo("tensor"));
        }

        [Test]
        public void DeferredPackedValues_AreStillValidatedWithinTheirBounds()
        {
            foreach (byte[] bytes in new[] {
                Model(new ProtoWriter().Bytes(7, new byte[] { 128 }).Int32(2, 1)),
                Model(new ProtoWriter().Bytes(4, new byte[] { 0, 0, 0 })),
                Model(new ProtoWriter().Bytes(10, new byte[] { 0, 0, 0, 0 })),
                Model(new ProtoWriter().Bytes(9, new byte[] { 1 })).AsSpan(0, 3).ToArray()
            }) Assert.Throws<InvalidDataException>(() => OnnxModelData.Parse(bytes));
        }

        static ProtoWriter External(string location, string offset, string length = null)
        {
            var tensor = new ProtoWriter().Int32(14, 1).String(8, "external")
                .Message(13, new ProtoWriter().String(1, "location").String(2, location))
                .Message(13, new ProtoWriter().String(1, "offset").String(2, offset));
            if (length != null) tensor.Message(13, new ProtoWriter().String(1, "length").String(2, length));
            return tensor;
        }

        [Test]
        public void ExternalRanges_AcceptOffsetsAboveTwoGiB_WithoutOpeningFiles()
        {
            var tensor = Single(External("weights.bin", "3221225472", "4294967296"));
            var range = tensor.GetExternalRange();
            Assert.That(range.Location, Is.EqualTo("weights.bin"));
            Assert.That(range.Offset, Is.EqualTo(3221225472L));
            Assert.That(range.Length, Is.EqualTo(4294967296L));
            Assert.That(tensor.Payloads, Is.Empty);
            Assert.That(tensor.IsExternal, Is.True);
            Assert.That(tensor.TryGetRawBytes(out _), Is.False);
            Assert.Throws<InvalidOperationException>(() => _ = tensor.DecodedByteLength);
        }

        [TestCase("-1", "1")]
        [TestCase("9223372036854775807", "1")]
        [TestCase("0", "bad")]
        public void InvalidExternalRanges_AreRejectedOnResolution(string offset, string length)
        {
            var tensor = Single(External("weights.bin", offset, length));
            Assert.Throws<InvalidDataException>(() => tensor.GetExternalRange());
        }

        [Test]
        public void ReadExternalTo_WritesTheDestination_AndSupportsChunks()
        {
            string directory = Path.Combine(Path.GetTempPath(), "onnx-external-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "weights.bin");
            try
            {
                File.WriteAllBytes(path, new byte[] { 99, 98, 1, 2, 3, 4, 5, 6, 7, 8 });
                var tensor = Single(External("weights.bin", "2"));
                var destination = new byte[4];
                tensor.ReadExternalTo(directory, destination, 4);
                Assert.That(destination, Is.EqualTo(new byte[] { 5, 6, 7, 8 }));
                tensor.ReadExternalTo(directory, destination.AsSpan(0, 2));
                Assert.That(destination, Is.EqualTo(new byte[] { 1, 2, 7, 8 }));
                Assert.Throws<InvalidDataException>(() => tensor.ReadExternalTo(directory, destination, 5));
                Assert.Throws<InvalidDataException>(() => Single(External("weights.bin", "2", "3")).ReadExternalTo(directory, destination));
                Assert.Throws<InvalidDataException>(() => Single(External("../weights.bin", "0")).ReadExternalTo(directory, destination));
                Assert.Throws<InvalidDataException>(() => Single(External(path, "0")).ReadExternalTo(directory, destination));
            }
            finally { File.Delete(path); Directory.Delete(directory); }
        }

        [Test]
        public void ReadExternalTo_Uses64BitOffsetBeyondTwoGiB()
        {
            string directory = Path.Combine(Path.GetTempPath(), "onnx-external-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "weights.bin");
            try
            {
                const long offset = 3L * 1024 * 1024 * 1024;
                using (var file = File.Create(path))
                {
#if UNITY_EDITOR_WIN
                    // Avoid allocating three GiB of real disk space for this regression.
                    if (!DeviceIoControl(file.SafeFileHandle, 0x900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
                        Assert.Ignore("The test filesystem does not support sparse files.");
#endif
                    file.Position = offset;
                    byte[] values = BitConverter.GetBytes(3.5f);
                    file.Write(values, 0, values.Length);
                }
                var destination = new byte[4];
                Single(External("weights.bin", offset.ToString(CultureInfo.InvariantCulture), "4"))
                    .ReadExternalTo(directory, destination);
                Assert.That(BitConverter.ToSingle(destination, 0), Is.EqualTo(3.5f));
            }
            finally { File.Delete(path); Directory.Delete(directory); }
        }

        [Test]
        public void ExternalDataReader_ReadsManyTensorsAndFiles_WithBothDestinationKinds()
        {
            string directory = Path.Combine(Path.GetTempPath(), "onnx-external-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(directory, "sub"));
            string first = Path.Combine(directory, "weights.bin"), second = Path.Combine(directory, "sub", "other.bin");
            try
            {
                File.WriteAllBytes(first, new byte[] { 10, 11, 12, 13, 14, 15 });
                File.WriteAllBytes(second, new byte[] { 20, 21, 22 });
                var a = Single(External("weights.bin", "0", "2"));
                var b = Single(External("weights.bin", "2", "4"));
                var c = Single(External("sub/other.bin", "1"));
                using (var reader = new OnnxExternalDataReader(directory))
                {
                    var bytes = new byte[2];
                    reader.Read(a, bytes);
                    Assert.That(bytes, Is.EqualTo(new byte[] { 10, 11 }));
                    var padded = new byte[5];
                    reader.Read(b, padded, 1, 3, 1);
                    Assert.That(padded, Is.EqualTo(new byte[] { 0, 13, 14, 15, 0 }));
                    Span<byte> span = stackalloc byte[2];
                    reader.Read(c, span);
                    Assert.That(span.ToArray(), Is.EqualTo(new byte[] { 21, 22 }));
                    // Reading again after another tensor moved the shared stream.
                    reader.Read(a, bytes);
                    Assert.That(bytes, Is.EqualTo(new byte[] { 10, 11 }));
                    Assert.Throws<InvalidDataException>(() => reader.Read(b, new byte[5]));
                    Assert.Throws<ArgumentOutOfRangeException>(() => reader.Read(b, new byte[2], 1, 2));
                    Assert.Throws<InvalidOperationException>(() => reader.Read(Single(new ProtoWriter().Float(4, 1)), new byte[4]));
                    reader.Dispose();
                    Assert.Throws<ObjectDisposedException>(() => reader.Read(a, bytes));
                }
                // Dispose closed the files.
                File.Delete(first);
            }
            finally
            {
                if (File.Exists(first)) File.Delete(first);
                File.Delete(second);
                Directory.Delete(directory, true);
            }
        }

#if UNITY_EDITOR_WIN
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle file, uint code,
            IntPtr input, uint inputLength, IntPtr output, uint outputLength, out uint returned, IntPtr overlapped);
#endif
    }
}
