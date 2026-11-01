using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Doji.ONNX.Editor.Tests.Burst
{
    // Covers all fields emitted by these benchmark fixtures, including every
    // tensor byte/value and every node edge/name/attribute. Schema-wide parity
    // remains the job of the independent conformance corpus and focused tests.
    internal sealed class BenchmarkDigest : IDisposable
    {
        readonly IncrementalHash m_Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        readonly float[] m_Floats = new float[8192];
        readonly long[] m_Longs = new long[8192];

        public static string Compute(ModelProto model)
        {
            using var digest = new BenchmarkDigest();
            digest.Int(model.IrVersion); digest.String(model.ProducerName);
            digest.Int(model.OpsetImport.Count);
            foreach (var opset in model.OpsetImport) { digest.String(opset.Domain); digest.Int(opset.Version); }
            var graph = model.Graph;
            digest.String(graph.Name);
            digest.Int(graph.Initializer.Count);
            foreach (var tensor in graph.Initializer)
            {
                digest.String(tensor.Name); digest.Int(tensor.DataType);
                digest.Longs(tensor.Dims); digest.Bytes(tensor.RawData);
                digest.Floats(tensor.FloatData); digest.Longs(tensor.Int64Data);
            }
            digest.Int(graph.Node.Count);
            foreach (var node in graph.Node)
            {
                digest.String(node.Name); digest.String(node.OpType);
                digest.Strings(node.Input); digest.Strings(node.Output);
                digest.Int(node.Attribute.Count);
                foreach (var attribute in node.Attribute)
                {
                    digest.String(attribute.Name); digest.Int((int)attribute.Type);
                    digest.Int(BitConverter.SingleToInt32Bits(attribute.F)); digest.Int(attribute.I);
                    digest.Bytes(attribute.S);
                }
            }
            digest.ValueInfos(graph.Input); digest.ValueInfos(graph.Output);
            return BitConverter.ToString(digest.m_Hash.GetHashAndReset()).Replace("-", "");
        }

        // Compare every emitted fixture value bit-for-bit. Compute SHA-256 once
        // for report provenance; repeating software SHA-256 in IL2CPP would
        // dominate benchmark wall time without strengthening exact equality.
        public static void AssertEqual(ModelProto expected, ModelProto actual)
        {
            Require(expected.IrVersion == actual.IrVersion && expected.ProducerName == actual.ProducerName);
            Require(expected.OpsetImport.Count == actual.OpsetImport.Count);
            for (int i = 0; i < expected.OpsetImport.Count; i++)
                Require(expected.OpsetImport[i].Domain == actual.OpsetImport[i].Domain && expected.OpsetImport[i].Version == actual.OpsetImport[i].Version);
            var a = expected.Graph; var b = actual.Graph;
            Require(a.Name == b.Name && a.Initializer.Count == b.Initializer.Count && a.Node.Count == b.Node.Count);
            for (int i = 0; i < a.Initializer.Count; i++)
            {
                var x = a.Initializer[i]; var y = b.Initializer[i];
                Require(x.Name == y.Name && x.DataType == y.DataType);
                ValuesEqual(x.Dims, y.Dims); BytesEqual(x.RawData, y.RawData);
                ValuesEqual(x.FloatData, y.FloatData); ValuesEqual(x.Int64Data, y.Int64Data);
            }
            for (int i = 0; i < a.Node.Count; i++)
            {
                var x = a.Node[i]; var y = b.Node[i];
                Require(x.Name == y.Name && x.OpType == y.OpType);
                StringsEqual(x.Input, y.Input); StringsEqual(x.Output, y.Output);
                Require(x.Attribute.Count == y.Attribute.Count);
                for (int n = 0; n < x.Attribute.Count; n++)
                {
                    var p = x.Attribute[n]; var q = y.Attribute[n];
                    Require(p.Name == q.Name && p.Type == q.Type && p.I == q.I &&
                        BitConverter.SingleToInt32Bits(p.F) == BitConverter.SingleToInt32Bits(q.F));
                    BytesEqual(p.S, q.S);
                }
            }
            InfosEqual(a.Input, b.Input); InfosEqual(a.Output, b.Output);
        }
        static void Require(bool condition)
        { if (!condition) throw new InvalidDataException("Benchmark output differs from the full reference model."); }
        static void BytesEqual(byte[] a, byte[] b)
        {
            Require((a == null) == (b == null));
            if (a != null) Require(a.AsSpan().SequenceEqual(b));
        }
        static void ValuesEqual<T>(List<T> a, List<T> b) where T : struct
        {
            Require(a.Count == b.Count);
            var first = new T[Math.Min(8192, a.Count)]; var second = new T[first.Length];
            for (int offset = 0; offset < a.Count;)
            {
                int count = Math.Min(first.Length, a.Count - offset);
                a.CopyTo(offset, first, 0, count); b.CopyTo(offset, second, 0, count);
                Require(MemoryMarshal.AsBytes(first.AsSpan(0, count)).SequenceEqual(MemoryMarshal.AsBytes(second.AsSpan(0, count))));
                offset += count;
            }
        }
        static void StringsEqual(List<string> a, List<string> b)
        { Require(a.Count == b.Count); for (int i = 0; i < a.Count; i++) Require(a[i] == b[i]); }
        static void InfosEqual(List<ValueInfoProto> a, List<ValueInfoProto> b)
        {
            Require(a.Count == b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Require(a[i].Name == b[i].Name && a[i].Type.ValueCase == b[i].Type.ValueCase);
                var x = a[i].Type.TensorType; var y = b[i].Type.TensorType;
                Require(x.ElemType == y.ElemType && x.Shape.Dim.Count == y.Shape.Dim.Count);
                for (int n = 0; n < x.Shape.Dim.Count; n++)
                {
                    var p = x.Shape.Dim[n]; var q = y.Shape.Dim[n];
                    Require(p.ValueCase == q.ValueCase && p.DimValue == q.DimValue && p.DimParam == q.DimParam);
                }
            }
        }

        void Int(long value)
        {
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, value); m_Hash.AppendData(bytes);
        }
        void Bytes(byte[] bytes)
        {
            Int(bytes == null ? -1 : bytes.Length);
            if (bytes != null) m_Hash.AppendData(bytes);
        }
        void String(string value)
        {
            if (value == null) { Int(-1); return; }
            Bytes(Encoding.UTF8.GetBytes(value));
        }
        void Strings(List<string> values) { Int(values.Count); foreach (string value in values) String(value); }
        void Floats(List<float> values)
        {
            Int(values.Count);
            for (int offset = 0; offset < values.Count;)
            {
                int count = Math.Min(m_Floats.Length, values.Count - offset);
                values.CopyTo(offset, m_Floats, 0, count);
                m_Hash.AppendData(MemoryMarshal.AsBytes(m_Floats.AsSpan(0, count))); offset += count;
            }
        }
        void Longs(List<long> values)
        {
            Int(values.Count);
            for (int offset = 0; offset < values.Count;)
            {
                int count = Math.Min(m_Longs.Length, values.Count - offset);
                values.CopyTo(offset, m_Longs, 0, count);
                m_Hash.AppendData(MemoryMarshal.AsBytes(m_Longs.AsSpan(0, count))); offset += count;
            }
        }
        void ValueInfos(List<ValueInfoProto> values)
        {
            Int(values.Count);
            foreach (var value in values)
            {
                String(value.Name); Int((int)value.Type.ValueCase);
                var tensor = value.Type.TensorType;
                Int(tensor.ElemType); Int(tensor.Shape.Dim.Count);
                foreach (var dim in tensor.Shape.Dim) { Int((int)dim.ValueCase); Int(dim.DimValue); String(dim.DimParam); }
            }
        }
        public void Dispose() => m_Hash.Dispose();
    }
}
