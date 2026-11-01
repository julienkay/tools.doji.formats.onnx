# protoc-gen-unity

A `protoc` plugin that generates the dependency-free C# deserializers in
`tools.doji.formats.onnx/Runtime/Onnx.cs` and `Runtime/OnnxSpan.cs`, and the
experimental native parser `tools.doji.formats.onnx.burst/Runtime/OnnxNative.cs`,
from `onnx/onnx.proto3`. Output names are relative to the repository root.

## Goals

- Generated code needs no `Google.Protobuf` and no reflection. Managed code
  calls `ProtoReader`; native code calls `NativeProtoReader`.
- Works on every platform Unity supports, including IL2CPP and Web.
- Deserialization only.
- Correct proto3 wire format: unknown fields are skipped, packed and unpacked
  repeated scalars are both accepted, singular messages merge.

## Non-goals

- Serialization, JSON, reflection, or descriptors.
- proto2, groups, `map<>`, and proto3 `optional`. Generation fails with a protoc
  error if a schema uses them.

## Regenerate `Onnx.cs`

Needs the .NET 8 SDK and `protoc` on the PATH.

```bash
dotnet build protoc-gen-unity -c Release
```

Then either use **Tools > Compile onnx.proto3** in the `projects/Onnx` companion
project, or run protoc from the repository root:

```bash
protoc --plugin=protoc-gen-unity=protoc-gen-unity/bin/Release/net8.0/protoc-gen-unity.exe --unity_out=. -I onnx onnx/onnx.proto3
```

Commit all three regenerated files together with the generator change. The stream
parser remains the reference implementation; the experimental Burst parser
lives in the separate, unreleased `tools.doji.formats.onnx.burst` package.

The plugin takes no options. Generation fails if protoc passes any.

See [internal-docs/code-generation.md](../internal-docs/code-generation.md) for
the generated shape.
