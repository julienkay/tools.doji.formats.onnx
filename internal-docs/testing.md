# Testing

EditMode tests live in `tools.doji.formats.onnx/Tests/Editor`. They build
protobuf bytes in memory and need no model files or Editor import APIs.

## Running

Open `projects/Onnx` and run **Window > General > Test Runner > EditMode**. The
companion project lists the package in `testables`.

From the command line, with no Editor open on the project:

```bash
unity test projects/Onnx --mode EditMode
```

## Test files

| File | Covers |
|---|---|
| `ProtoReaderTests.cs` | Varints (including 10-byte negative int32), tags, zig-zag, little-endian fixed values, short reads, length limits, skipping each wire type, `EnsureSeekable` |
| `GeneratedParserTests.cs` | Generated `Onnx.cs`: enum values, negative int32, packed and unpacked repeated scalars, unknown fields, wire-type mismatches, nested and merged messages, bounds errors, oneofs, non-seekable and short-read streams, sealed types |
| `OnnxModelSignatureReaderTests.cs` | Streaming signature reads, payload skipping, bounds errors |
| `ProtoTestStreams.cs` | Helpers: `ProtoWriter` builds wire bytes; `TrickleStream` returns one byte per read and can refuse seeking |

## Rules

- Every parsing change gets a focused test, including unknown-field skipping.
- Write the test against wire bytes from `ProtoWriter`, not against another
  parser's output.
- Malformed input must throw `InvalidDataException` or `EndOfStreamException`,
  never hang, over-allocate, or read into a sibling field.

## Checking against the official parser

Before a release or after a generator change, compare the generated parser with
`Google.Protobuf`: generate official classes with
`protoc --csharp_out <dir> -I onnx onnx/onnx.proto3`, parse the same bytes with
both, and compare every field. Use real models and random `ModelProto`s
serialized by the official library. This check is not part of the package
because the package must not depend on `Google.Protobuf`.
