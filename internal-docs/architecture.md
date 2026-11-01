# Architecture

The repository turns `onnx/onnx.proto3` into plain C# deserializers that run in
Unity without a protobuf library.

## Flow

```text
onnx/onnx.proto3
   |  protoc (build time)
   v
CodeGeneratorRequest  ->  protoc-gen-unity  ->  Onnx.cs
                                                  |
                                                  v
                      tools.doji.formats.onnx: Onnx.cs + ProtoReader (runtime)
```

## Dependencies

| Component | May use `Google.Protobuf` | Why |
|---|---|---|
| `protoc-gen-unity` | Yes | Build time only. Plugin requests are protobuf messages. |
| Generated `Onnx.cs` | No | Ships in the package. |
| `OnnxSpan.cs`, `ProtoSpanReader`, `OnnxModelData` | No | Direct-buffer parsing and tensor ranges in the base assembly. |
| `ProtoReader`, `OnnxModelSignatureReader` | No | Ship in the package. |
| `Doji.Onnx.Burst` | No | Separate experimental package `tools.doji.formats.onnx.burst`; uses only Unity Burst and Collections. Not released. |
| Comparison checks against official C# output | Yes | Never shipped. |

## Components

### `protoc-gen-unity`

A .NET 8 console program that `protoc` runs as a plugin. It reads the
`CodeGeneratorRequest` from stdin, builds a symbol table of all message and
enum names, and writes managed and native C# files per input `.proto`. It reports unsupported
schema features (proto2, groups, maps, proto3 `optional`) as a protoc error.
See [code-generation.md](code-generation.md).

### Generated `Onnx.cs`

One `sealed partial` class per message, one enum per enum, in namespace
`Doji.ONNX`. Each message has `Deserialize(Stream)` and
`MergeFrom(Stream, long end)`.

### `ProtoReader`

Wire-format primitives: varints, fixed-size values, length-delimited values,
field skipping, and bounds checks. See
[proto-reader-runtime.md](proto-reader-runtime.md).

### Span parser and deferred tensor data

The direct span parser in `OnnxSpan.cs` is the default way to read a model. It
uses the same managed types as `Onnx.cs`. `OnnxModelData` uses the same parser,
retains validated tensor ranges instead of tensor data, and decodes or reads
that data into caller storage. See [buffer-parsing.md](buffer-parsing.md).

### Experimental native parser

`NativeFileGenerator.cs` emits `tools.doji.formats.onnx.burst/Runtime/OnnxNative.cs`: explicit ONNX
schema switches for the native scanner and conversion to the existing managed
types. `NativeProtoReader` reads bounded wire values through pointers, and
`NativeOnnxModel` owns a flat native index over borrowed input. Parsing and
packed-varint conversion run synchronous Burst jobs.

All its types are internal. `InternalsVisibleTo` exposes them to the Burst
tests and the player benchmark assembly only. It is kept for comparison: in an
IL2CPP player it is faster than the span parser only for packed varints. It
lives in the separate package `tools.doji.formats.onnx.burst`, which is not
released, so the shipped package has no Burst code. See [native-parser.md](native-parser.md).

### `OnnxModelSignatureReader`

A hand-written streaming reader for graph inputs that never loads weights.
See [signature-reader.md](signature-reader.md).

## Why protoc

Parsing and resolving `.proto` files is a large task. `protoc` hands the plugin
resolved descriptors, so the generator never parses `.proto` text.

## Why not the official C# output

`protoc --csharp_out` output needs the `Google.Protobuf` runtime. The package
trades the full protobuf API (serialization, reflection, JSON) for zero runtime
dependencies and explicit generated code that works under IL2CPP and on the Web.
