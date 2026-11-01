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
| `tools.doji.formats.onnx.burst/Tests/Editor/NativeParserTests.cs` | Actual Burst execution, managed parity, zero-copy payloads, packed block boundaries, unknown fields, oneofs, merges, malformed lengths/varints and nesting bounds |
| `tools.doji.formats.onnx.burst/Tests/Editor/NativeParserBenchmarks.cs` | Synthetic files and separate native indexing, full materialization and managed-reference measurements |
| `SpanParserTests.cs` | Direct buffer parsing, packed/unpacked fields, bit preservation, strings, slices, unknown fields, oneofs, merges, malformed input, depth and official corpus |
| `TensorRangeTests.cs` | `OnnxModelData`: tensor lookup, borrowed raw bytes, decoding of every inline field into the raw_data layout, range order, raw last-value semantics, encoded validation, 64-bit external descriptors, external reads with bounds, chunks and a sparse file with a 3 GiB offset, and `OnnxExternalDataReader` file reuse across tensors and files, both destination kinds and disposal |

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

The build-time tool in `tooling/conformance` performs this independent check
and saves 128 deterministic models to `projects/Onnx/Logs/Conformance`:

```powershell
dotnet run --project tooling/conformance -c Release
```

`OfficialParserCorpus_MatchesManagedReference` in the Burst package parses every corpus file
through the Burst scanner and generated materializer and compares every
property with the verified reference. Without the optional corpus, this test
is skipped. Neither the tool nor its dependencies ship with the package.

For repeatable tests and large-file benchmarks, run
`tooling/benchmarks/Run-UnityBenchmarks.ps1` with `-EditorPath` pointing to the
project's Editor. It checks the project lock, bounds each process, validates
fresh test XML and benchmark JSON, and leaves logs under `projects/Onnx/Logs`.
See [native-parser.md](native-parser.md) for measurement details.

`Run-PlayerBenchmarks.ps1` builds an isolated, non-development Windows player
under the ignored Logs directory. It reuses the same benchmark sources, records
the backend and safety-check define, validates the build result and player JSON,
and compares every emitted fixture tensor value and node field exactly outside
timed regions. A reference SHA-256 is computed once for report provenance.
