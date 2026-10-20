# protoc-gen-unity

A `protoc` plugin that generates the dependency-free C# deserializers in
`tools.doji.formats.onnx/Runtime/Onnx.cs` from `onnx/onnx.proto3`.

## Goals

- Generated code needs no `Google.Protobuf` and no reflection. It calls only
  `ProtoReader`.
- Works on every platform Unity supports, including IL2CPP and Web.
- Deserialization only.
- Correct proto3 wire format: unknown fields are skipped, packed and unpacked
  repeated scalars are both accepted, singular messages merge.

## Non-goals

- Serialization, JSON, reflection, or descriptors.
- proto2, groups, `map<>`, and proto3 `optional`. Generation fails with a protoc
  error if a schema uses them.
- Beating `Google.Protobuf` on speed or memory.

## Regenerate `Onnx.cs`

Needs the .NET 8 SDK and `protoc` on the PATH.

```bash
dotnet build protoc-gen-unity -c Release
```

Then either use **Tools > Compile onnx.proto3** in the `projects/Onnx` companion
project, or run protoc from the repository root:

```bash
protoc --plugin=protoc-gen-unity=protoc-gen-unity/bin/Release/net8.0/protoc-gen-unity.exe --unity_out=tools.doji.formats.onnx/Runtime -I onnx onnx/onnx.proto3
```

Commit the regenerated file together with the generator change.

## Options

Pass options as `--unity_out=<options>:<dir>`, comma-separated.

| Option | Values | Effect |
|---|---|---|
| `visibility` | `public` (default), `internal` | Access modifier of top-level types. Nested types stay `public` inside their parent. |

`tools.doji.onnx-model-loader` compiles an internal copy of `Onnx.cs` and
`ProtoReader.cs` into a Sentis assembly, made with `visibility=internal`. After
changing the generator, `onnx.proto3`, or `ProtoReader.cs`, run its
`tools/sync-onnx-parser/sync.sh`; its `OnnxParserCopyTests` fail until then. See
[internal-docs/code-generation.md](../internal-docs/code-generation.md) for the
generated shape.
