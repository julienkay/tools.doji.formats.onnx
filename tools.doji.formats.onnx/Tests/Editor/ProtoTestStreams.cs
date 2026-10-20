using System;
using System.IO;
using System.Text;

namespace Doji.ONNX.Editor.Tests
{
    /// <summary>Builds protobuf wire-format bytes for synthetic test messages.</summary>
    internal sealed class ProtoWriter
    {
        readonly MemoryStream m_Stream = new MemoryStream();

        public byte[] ToArray() => m_Stream.ToArray();

        public ProtoWriter Tag(int field, int wireType)
        {
            return RawVarint((ulong)(((long)field << 3) | (uint)wireType));
        }

        public ProtoWriter RawVarint(ulong value)
        {
            while (value >= 0x80)
            {
                m_Stream.WriteByte((byte)(value | 0x80));
                value >>= 7;
            }

            m_Stream.WriteByte((byte)value);
            return this;
        }

        /// <summary>Writes an int32 the way protobuf does: negative values take 10 bytes.</summary>
        public ProtoWriter RawInt32(int value) => RawVarint((ulong)(long)value);

        public ProtoWriter RawFixed32(uint value)
        {
            for (int i = 0; i < 4; i++)
                m_Stream.WriteByte((byte)(value >> (8 * i)));
            return this;
        }

        public ProtoWriter RawFixed64(ulong value)
        {
            for (int i = 0; i < 8; i++)
                m_Stream.WriteByte((byte)(value >> (8 * i)));
            return this;
        }

        public ProtoWriter RawFloat(float value) => RawFixed32((uint)BitConverter.SingleToInt32Bits(value));
        public ProtoWriter RawDouble(double value) => RawFixed64((ulong)BitConverter.DoubleToInt64Bits(value));

        public ProtoWriter RawBytes(byte[] bytes)
        {
            m_Stream.Write(bytes, 0, bytes.Length);
            return this;
        }

        public ProtoWriter Varint(int field, ulong value) => Tag(field, 0).RawVarint(value);
        public ProtoWriter Int64(int field, long value) => Varint(field, (ulong)value);
        public ProtoWriter Int32(int field, int value) => Tag(field, 0).RawInt32(value);
        public ProtoWriter Fixed32(int field, uint value) => Tag(field, 5).RawFixed32(value);
        public ProtoWriter Fixed64(int field, ulong value) => Tag(field, 1).RawFixed64(value);
        public ProtoWriter Float(int field, float value) => Tag(field, 5).RawFloat(value);
        public ProtoWriter Double(int field, double value) => Tag(field, 1).RawDouble(value);
        public ProtoWriter String(int field, string value) => Bytes(field, Encoding.UTF8.GetBytes(value));

        public ProtoWriter Bytes(int field, byte[] value)
        {
            return Tag(field, 2).RawVarint((ulong)value.Length).RawBytes(value);
        }

        /// <summary>Writes a nested message or a packed repeated payload.</summary>
        public ProtoWriter Message(int field, ProtoWriter message) => Bytes(field, message.ToArray());
    }

    /// <summary>
    /// A stream that returns at most one byte per <see cref="Read(byte[], int, int)"/> call.
    /// Short reads are legal for any <see cref="Stream"/>, so readers must loop.
    /// </summary>
    internal sealed class TrickleStream : Stream
    {
        readonly byte[] m_Bytes;
        readonly bool m_CanSeek;
        long m_Position;

        public TrickleStream(byte[] bytes, bool canSeek = true)
        {
            m_Bytes = bytes;
            m_CanSeek = canSeek;
        }

        public override bool CanRead => true;
        public override bool CanSeek => m_CanSeek;
        public override bool CanWrite => false;
        public override long Length => m_CanSeek ? m_Bytes.Length : throw new NotSupportedException();

        public override long Position
        {
            get => m_CanSeek ? m_Position : throw new NotSupportedException();
            set
            {
                if (!m_CanSeek)
                    throw new NotSupportedException();
                m_Position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count <= 0 || m_Position >= m_Bytes.Length)
                return 0;

            buffer[offset] = m_Bytes[m_Position++];
            return 1;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            if (!m_CanSeek)
                throw new NotSupportedException();

            m_Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => m_Position + offset,
                SeekOrigin.End => m_Bytes.Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, null)
            };
            return m_Position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
