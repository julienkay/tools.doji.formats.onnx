# ProtoReader Runtime

`ProtoReader` is the tiny runtime dependency used by generated classes.

It handles protobuf wire-format primitives only. It is not a full protobuf runtime.

## Wire types

| Wire type | Name | Used for |
|---:|---|---|
| 0 | Varint | int32, int64, uint32, uint64, sint32, sint64, bool, enum |
| 1 | Fixed64 | fixed64, sfixed64, double |
| 2 | Length-delimited | string, bytes, nested messages, packed repeated fields |
| 5 | Fixed32 | fixed32, sfixed32, float |

Groups are deprecated and not supported.

## Minimal implementation

```csharp
using System;
using System.IO;
using System.Text;

public static class ProtoReader
{
    public static uint ReadVarint32(Stream stream)
    {
        int shift = 0;
        uint result = 0;

        while (shift < 32)
        {
            int b = stream.ReadByte();
            if (b < 0)
                throw new EndOfStreamException();

            result |= (uint)(b & 0x7F) << shift;

            if ((b & 0x80) == 0)
                return result;

            shift += 7;
        }

        // A uint32 varint may technically occupy up to 5 bytes.
        // If more continuation bytes appear, treat it as malformed.
        throw new InvalidDataException("Malformed varint32.");
    }

    public static ulong ReadVarint64(Stream stream)
    {
        int shift = 0;
        ulong result = 0;

        while (shift < 64)
        {
            int b = stream.ReadByte();
            if (b < 0)
                throw new EndOfStreamException();

            result |= (ulong)(b & 0x7F) << shift;

            if ((b & 0x80) == 0)
                return result;

            shift += 7;
        }

        throw new InvalidDataException("Malformed varint64.");
    }

    public static int DecodeZigZag32(uint value)
    {
        return (int)((value >> 1) ^ (uint)-(int)(value & 1));
    }

    public static long DecodeZigZag64(ulong value)
    {
        return (long)((value >> 1) ^ (ulong)-(long)(value & 1));
    }

    public static uint ReadFixed32(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[4];
        ReadExactly(stream, buffer);

        return
            (uint)buffer[0]
            | ((uint)buffer[1] << 8)
            | ((uint)buffer[2] << 16)
            | ((uint)buffer[3] << 24);
    }

    public static ulong ReadFixed64(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[8];
        ReadExactly(stream, buffer);

        return
            (ulong)buffer[0]
            | ((ulong)buffer[1] << 8)
            | ((ulong)buffer[2] << 16)
            | ((ulong)buffer[3] << 24)
            | ((ulong)buffer[4] << 32)
            | ((ulong)buffer[5] << 40)
            | ((ulong)buffer[6] << 48)
            | ((ulong)buffer[7] << 56);
    }

    public static float ReadFloat(Stream stream)
    {
        uint value = ReadFixed32(stream);
        return BitConverter.Int32BitsToSingle((int)value);
    }

    public static double ReadDouble(Stream stream)
    {
        ulong value = ReadFixed64(stream);
        return BitConverter.Int64BitsToDouble((long)value);
    }

    public static string ReadString(Stream stream)
    {
        byte[] bytes = ReadBytes(stream);
        return Encoding.UTF8.GetString(bytes);
    }

    public static byte[] ReadBytes(Stream stream)
    {
        uint length = ReadVarint32(stream);
        if (length > int.MaxValue)
            throw new InvalidDataException("Length-delimited field is too large.");

        byte[] buffer = new byte[length];
        int offset = 0;

        while (offset < buffer.Length)
        {
            int read = stream.Read(buffer, offset, buffer.Length - offset);
            if (read <= 0)
                throw new EndOfStreamException();

            offset += read;
        }

        return buffer;
    }

    public static void SkipField(Stream stream, int wireType)
    {
        switch (wireType)
        {
            case 0:
                ReadVarint64(stream);
                return;

            case 1:
                SkipBytes(stream, 8);
                return;

            case 2:
                uint length = ReadVarint32(stream);
                if (length > int.MaxValue)
                    throw new InvalidDataException("Length-delimited field is too large.");
                SkipBytes(stream, (int)length);
                return;

            case 5:
                SkipBytes(stream, 4);
                return;

            default:
                throw new InvalidDataException($"Unsupported protobuf wire type: {wireType}.");
        }
    }

    private static void SkipBytes(Stream stream, int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));

        if (stream.CanSeek)
        {
            stream.Seek(count, SeekOrigin.Current);
            return;
        }

        byte[] buffer = new byte[Math.Min(count, 4096)];
        int remaining = count;

        while (remaining > 0)
        {
            int read = stream.Read(buffer, 0, Math.Min(buffer.Length, remaining));
            if (read <= 0)
                throw new EndOfStreamException();

            remaining -= read;
        }
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        int offset = 0;

        while (offset < buffer.Length)
        {
            int read = stream.Read(buffer.Slice(offset));
            if (read <= 0)
                throw new EndOfStreamException();

            offset += read;
        }
    }
}
```

## Notes

### Endianness

Protobuf fixed32 and fixed64 are little-endian. `ReadFixed32` and `ReadFixed64` assemble bytes explicitly to avoid relying on machine endianness.

### Nested messages

The first implementation reads nested messages by allocating a byte array:

```csharp
Nested.Deserialize(new MemoryStream(ProtoReader.ReadBytes(stream)))
```

This is simple and correct. A future performance version can add a bounded reader so nested messages can parse without copying.

### Unknown fields

Unknown fields are skipped by wire type. This is required for forward compatibility with newer ONNX schema versions.

### Unsupported wire types

Groups use wire types 3 and 4. They are deprecated and not expected for ONNX. The runtime throws for them.
