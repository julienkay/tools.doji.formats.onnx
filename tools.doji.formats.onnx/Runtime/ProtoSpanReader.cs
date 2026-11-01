using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace Doji.ONNX
{
    /// <summary>Bounded buffer primitives for the generated span parser. Contains no schema decisions.</summary>
    internal ref struct ProtoSpanReader
    {
        readonly ReadOnlySpan<byte> m_Data;
        readonly int m_MaxDepth;
        readonly TensorRangeCollector m_Tensors;
        int m_Limit;
        int m_Depth;
        public int Position;

        public ProtoSpanReader(ReadOnlySpan<byte> data, int maxDepth, TensorRangeCollector tensors = null)
        {
            if (maxDepth < 1 || maxDepth > 256) throw new ArgumentOutOfRangeException(nameof(maxDepth));
            m_Data = data; m_Limit = data.Length; Position = 0;
            m_MaxDepth = maxDepth; m_Depth = 0;
            m_Tensors = tensors;
        }

        public bool CapturesTensorPayloads => m_Tensors != null;
        public void CaptureTensor(TensorProto tensor, int field, int wire, int offset, int length) =>
            m_Tensors.Capture(tensor, new TensorPayloadRange(field, wire, offset, length));
        public void CompleteTensor(TensorProto tensor) => m_Tensors?.GetOrAdd(tensor);

        public int EnterMessage(int end)
        {
            if (end < Position || end > m_Limit) Invalid();
            if (m_Depth >= m_MaxDepth) throw new InvalidDataException("Protobuf nesting limit exceeded.");
            int previous = m_Limit;
            m_Limit = end; m_Depth++;
            return previous;
        }
        public void LeaveMessage(int previousLimit) { m_Limit = previousLimit; m_Depth--; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong ReadVarint64() => ReadVarint64(m_Limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong ReadVarint64(int end)
        {
            if (Position >= end) Invalid();
            uint first = m_Data[Position++];
            return first < 128 ? first : ReadVarintSlow(first, end);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        ulong ReadVarintSlow(uint first, int end)
        {
            ulong value = first & 127;
            for (int shift = 7; shift <= 63; shift += 7)
            {
                if (Position >= end) Invalid();
                uint b = m_Data[Position++];
                if (shift == 63 && b > 1) Invalid();
                value |= (ulong)(b & 127) << shift;
                if (b < 128) return value;
            }
            Invalid(); return 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint ReadTag()
        {
            ulong tag = ReadVarint64();
            if (tag > uint.MaxValue || (tag >> 3) == 0) Invalid();
            return (uint)tag;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<byte> ReadSpan(int count)
        {
            if (count < 0 || count > m_Limit - Position) Invalid();
            var result = m_Data.Slice(Position, count);
            Position += count;
            return result;
        }
        public uint ReadFixed32() => BinaryPrimitives.ReadUInt32LittleEndian(ReadSpan(4));
        public ulong ReadFixed64() => BinaryPrimitives.ReadUInt64LittleEndian(ReadSpan(8));
        public int ReadLengthDelimitedEnd()
        {
            ulong length = ReadVarint64();
            if (length > (ulong)(m_Limit - Position)) Invalid();
            return Position + (int)length;
        }
        public string ReadString()
        {
            int end = ReadLengthDelimitedEnd();
            return Encoding.UTF8.GetString(ReadSpan(end - Position));
        }
        public byte[] ReadBytes()
        {
            int end = ReadLengthDelimitedEnd();
            return ReadSpan(end - Position).ToArray();
        }
        public void SkipField(int wireType)
        {
            switch (wireType)
            {
                case 0: ReadVarint64(); break;
                case 1: ReadSpan(8); break;
                case 2: Position = ReadLengthDelimitedEnd(); break;
                case 5: ReadSpan(4); break;
                default: throw new InvalidDataException("Unsupported protobuf wire type.");
            }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Invalid() => throw new InvalidDataException("Malformed or truncated protobuf value.");
    }
}
