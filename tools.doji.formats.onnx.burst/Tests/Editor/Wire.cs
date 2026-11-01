using System.IO;
using System.Text;

namespace Doji.ONNX.Editor.Tests.Burst
{
    internal sealed class Wire
    {
        readonly MemoryStream m_Stream = new MemoryStream();
        public byte[] Bytes => m_Stream.ToArray();
        public Wire Raw(params byte[] bytes) { m_Stream.Write(bytes, 0, bytes.Length); return this; }
        public Wire Var(ulong value)
        {
            while (value >= 128) { m_Stream.WriteByte((byte)(value | 128)); value >>= 7; }
            m_Stream.WriteByte((byte)value); return this;
        }
        public Wire Tag(int field, int wire) => Var(((ulong)field << 3) | (uint)wire);
        public Wire Int(int field, long value) => Tag(field, 0).Var(unchecked((ulong)value));
        public Wire Data(int field, byte[] bytes) => Tag(field, 2).Var((ulong)bytes.Length).Raw(bytes);
        public Wire Message(int field, Wire message) => Data(field, message.Bytes);
        public Wire String(int field, string text) => Data(field, Encoding.UTF8.GetBytes(text));
        public Wire Fixed(int field, ulong bits, int size)
        {
            Tag(field, size == 4 ? 5 : 1);
            for (int i = 0; i < size; i++) m_Stream.WriteByte((byte)(bits >> (8 * i)));
            return this;
        }
    }
}
