using System.IO;
using NUnit.Framework;

namespace Doji.ONNX.Editor.Tests
{
    public class ProtoReaderTests
    {
        static MemoryStream Bytes(ProtoWriter writer) => new MemoryStream(writer.ToArray());

        [Test]
        public void ReadVarint32_TenByteNegativeInt32_TruncatesToLow32Bits()
        {
            using var stream = Bytes(new ProtoWriter().RawInt32(-1));

            Assert.That(ProtoReader.ReadVarint32(stream), Is.EqualTo(uint.MaxValue));
            Assert.That(stream.Position, Is.EqualTo(10));
        }

        [Test]
        public void ReadInt32_NegativeValue_ReturnsValue()
        {
            using var stream = Bytes(new ProtoWriter().RawInt32(-128).RawInt32(int.MinValue).RawInt32(42));

            Assert.That(ProtoReader.ReadInt32(stream), Is.EqualTo(-128));
            Assert.That(ProtoReader.ReadInt32(stream), Is.EqualTo(int.MinValue));
            Assert.That(ProtoReader.ReadInt32(stream), Is.EqualTo(42));
        }

        [Test]
        public void ReadInt64_NegativeValue_ReturnsValue()
        {
            using var stream = Bytes(new ProtoWriter().RawVarint(unchecked((ulong)-5L)));

            Assert.That(ProtoReader.ReadInt64(stream), Is.EqualTo(-5L));
        }

        [Test]
        public void ReadVarint_MoreThanTenBytes_Throws()
        {
            var bytes = new byte[11];
            for (int i = 0; i < 10; i++)
                bytes[i] = 0x80;

            Assert.Throws<InvalidDataException>(() => ProtoReader.ReadVarint32(new MemoryStream(bytes)));
            Assert.Throws<InvalidDataException>(() => ProtoReader.ReadVarint64(new MemoryStream(bytes)));
        }

        [Test]
        public void ReadVarint_TruncatedStream_ThrowsEndOfStream()
        {
            Assert.Throws<EndOfStreamException>(() => ProtoReader.ReadVarint64(new MemoryStream(new byte[] { 0x80 })));
        }

        [Test]
        public void ReadTag_ZeroTag_Throws()
        {
            Assert.Throws<InvalidDataException>(() => ProtoReader.ReadTag(new MemoryStream(new byte[] { 0 })));
        }

        [Test]
        public void DecodeZigZag_RoundTripsSignedValues()
        {
            Assert.That(ProtoReader.DecodeZigZag32(0), Is.EqualTo(0));
            Assert.That(ProtoReader.DecodeZigZag32(1), Is.EqualTo(-1));
            Assert.That(ProtoReader.DecodeZigZag32(2), Is.EqualTo(1));
            Assert.That(ProtoReader.DecodeZigZag32(uint.MaxValue), Is.EqualTo(int.MinValue));
            Assert.That(ProtoReader.DecodeZigZag64(ulong.MaxValue), Is.EqualTo(long.MinValue));
        }

        [Test]
        public void ReadFixed_IsLittleEndian()
        {
            using var stream = new MemoryStream(new byte[]
            {
                0x01, 0x02, 0x03, 0x04,
                0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08
            });

            Assert.That(ProtoReader.ReadFixed32(stream), Is.EqualTo(0x04030201u));
            Assert.That(ProtoReader.ReadFixed64(stream), Is.EqualTo(0x0807060504030201ul));
        }

        [Test]
        public void ReadFloatAndDouble_WithShortReads_ReturnsValues()
        {
            using var stream = new TrickleStream(new ProtoWriter().RawFloat(1.5f).RawDouble(-2.25).ToArray());

            Assert.That(ProtoReader.ReadFloat(stream), Is.EqualTo(1.5f));
            Assert.That(ProtoReader.ReadDouble(stream), Is.EqualTo(-2.25));
        }

        [Test]
        public void ReadFloat_TruncatedStream_ThrowsEndOfStream()
        {
            Assert.Throws<EndOfStreamException>(() => ProtoReader.ReadFloat(new MemoryStream(new byte[] { 0, 0 })));
        }

        [Test]
        public void ReadBytes_WithShortReads_ReadsWholePayload()
        {
            var payload = new byte[] { 1, 2, 3, 4, 5, 6, 7 };
            var bytes = new ProtoWriter().RawVarint((ulong)payload.Length).RawBytes(payload).ToArray();
            using var stream = new TrickleStream(bytes);

            Assert.That(ProtoReader.ReadBytes(stream, stream.Length), Is.EqualTo(payload));
        }

        [Test]
        public void ReadString_WithShortReads_DecodesUtf8()
        {
            var bytes = new ProtoWriter().Bytes(1, System.Text.Encoding.UTF8.GetBytes("größe")).ToArray();
            using var stream = new TrickleStream(bytes);
            ProtoReader.ReadTag(stream);

            Assert.That(ProtoReader.ReadString(stream, stream.Length), Is.EqualTo("größe"));
        }

        [Test]
        public void ReadBytes_LengthBeyondLimit_ThrowsBeforeAllocating()
        {
            // Declares a 4 GB payload in a 5-byte stream.
            using var stream = Bytes(new ProtoWriter().RawVarint(0xFFFFFFF0));

            Assert.Throws<InvalidDataException>(() => ProtoReader.ReadBytes(stream, stream.Length));
        }

        [Test]
        public void ReadBytes_LengthBeyondMessageEnd_Throws()
        {
            using var stream = Bytes(new ProtoWriter().RawVarint(4).RawBytes(new byte[] { 1, 2, 3, 4 }));

            // The stream holds the payload, but the enclosing message ends before it does.
            Assert.Throws<InvalidDataException>(() => ProtoReader.ReadBytes(stream, 3));
        }

        [Test]
        public void ReadLengthDelimitedEnd_ReturnsAbsoluteEnd()
        {
            using var stream = Bytes(new ProtoWriter().RawVarint(3).RawBytes(new byte[] { 1, 2, 3 }));

            Assert.That(ProtoReader.ReadLengthDelimitedEnd(stream, stream.Length), Is.EqualTo(4));
            Assert.That(stream.Position, Is.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(5)]
        public void SkipField_EachWireType_MovesPastValue(int wireType)
        {
            var writer = new ProtoWriter();
            switch (wireType)
            {
                case 0: writer.RawVarint(300); break;
                case 1: writer.RawFixed64(7); break;
                case 2: writer.RawVarint(3).RawBytes(new byte[] { 1, 2, 3 }); break;
                case 5: writer.RawFixed32(7); break;
            }
            writer.RawVarint(99);
            using var stream = Bytes(writer);

            ProtoReader.SkipField(stream, wireType, stream.Length);

            Assert.That(ProtoReader.ReadVarint32(stream), Is.EqualTo(99));
        }

        [Test]
        public void EnsureSeekable_NonSeekableStream_CopiesRemainingContent()
        {
            var bytes = new ProtoWriter().RawVarint(99).ToArray();

            var seekable = ProtoReader.EnsureSeekable(new TrickleStream(bytes, canSeek: false));

            Assert.That(seekable.CanSeek, Is.True);
            Assert.That(ProtoReader.ReadVarint32(seekable), Is.EqualTo(99));
        }

        [Test]
        public void EnsureSeekable_SeekableStream_ReturnsSameStream()
        {
            using var stream = new MemoryStream();

            Assert.That(ProtoReader.EnsureSeekable(stream), Is.SameAs(stream));
        }

        [TestCase(1, 7)]
        [TestCase(2, 3)]
        [TestCase(5, 3)]
        public void SkipField_PastMessageEnd_Throws(int wireType, int end)
        {
            var writer = new ProtoWriter();
            if (wireType == 2)
                writer.RawVarint(8).RawBytes(new byte[8]);
            else
                writer.RawFixed64(0);
            using var stream = Bytes(writer);

            Assert.Throws<InvalidDataException>(() => ProtoReader.SkipField(stream, wireType, end));
        }

        [TestCase(3)]
        [TestCase(4)]
        [TestCase(6)]
        [TestCase(7)]
        public void SkipField_GroupOrInvalidWireType_Throws(int wireType)
        {
            using var stream = new MemoryStream(new byte[16]);

            Assert.Throws<InvalidDataException>(() => ProtoReader.SkipField(stream, wireType, stream.Length));
        }
    }
}
