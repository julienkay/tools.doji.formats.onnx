# ProtoReader Runtime

`ProtoReader` (`tools.doji.formats.onnx/Runtime/ProtoReader.cs`) holds the
wire-format primitives that generated code and streaming readers call. It is
not a protobuf runtime: it knows nothing about messages or schemas. Keep
complex behavior in the generator.

## Wire types

| Wire type | Name | Used for |
|---:|---|---|
| 0 | Varint | int32, int64, uint32, uint64, sint32, sint64, bool, enum |
| 1 | Fixed64 | fixed64, sfixed64, double |
| 2 | Length-delimited | string, bytes, messages, packed repeated scalars |
| 5 | Fixed32 | fixed32, sfixed32, float |

Groups (3 and 4) and the unused types 6 and 7 throw `InvalidDataException`.

## Limits and positions

Every method that reads or skips a length-delimited or fixed-size value takes
`limit`: the absolute stream position where the enclosing message ends. A value
that would run past `limit` throws `InvalidDataException` before anything is
read or allocated. So a corrupt length can neither read into a sibling field
nor allocate a multi-gigabyte buffer.

These methods use `Stream.Position` and need a seekable stream.
`EnsureSeekable` returns the stream itself, or copies a non-seekable stream
into a `MemoryStream`.

`ReadLengthDelimitedEnd(stream, limit)` reads a length prefix and returns the
absolute end of the value. Readers loop `while (stream.Position < end)` and
then call `ExpectEnd(stream, end)`, which throws if a field ran past `end`.

## Primitives

- **Varints.** `ReadVarint64` accepts up to 10 bytes and throws on more.
  `ReadVarint32` reads the same way and keeps the low 32 bits. That is required:
  protobuf writes a negative `int32` or enum as a 10-byte, sign-extended varint.
  `ReadInt32`, `ReadInt64`, and `ReadBool` wrap these.
- **Tags.** `ReadTag` rejects field number 0.
- **Fixed-size values.** `ReadFixed32` and `ReadFixed64` assemble
  little-endian bytes explicitly, so they do not depend on the machine's
  endianness. `ReadFloat` and `ReadDouble` reinterpret those bits.
- **Bytes and strings.** `ReadBytes` and `ReadString` (UTF-8) read the whole
  payload, looping because `Stream.Read` may return fewer bytes than asked.
  A stream that ends early throws `EndOfStreamException`.
- **Skipping.** `SkipField(stream, wireType, limit)` seeks past fixed-size and
  length-delimited values without reading them, and reads varints.
- **Packed fixed-size runs.** `PackedFixedCount` returns the value count and
  throws if the run length is not a multiple of the value size.

## Errors

| Problem | Exception |
|---|---|
| Value runs past its enclosing message, bad tag, varint over 10 bytes, unsupported wire type | `InvalidDataException` |
| The stream ends inside a value that fits its message | `EndOfStreamException` |
| `null` stream | `ArgumentNullException` |

## Unknown fields

Unknown fields, and known fields with an unexpected wire type, are skipped.
This keeps older packages reading files written against newer ONNX schemas.
