# ONNX Notes

ONNX `.onnx` files are protobuf binary files based on `onnx.proto3`.

## Why ONNX is a good fit

ONNX models are structured, schema-driven protobuf files. A generated direct parser can read model metadata and graph structure without shipping the official protobuf runtime.

## ONNX protobuf characteristics

ONNX uses:

- proto3 syntax
- top-level messages such as `ModelProto`, `GraphProto`, `NodeProto`, `TensorProto`
- nested messages such as `TypeProto.Tensor`
- nested enums
- repeated fields
- oneof fields
- bytes fields for raw tensor data

ONNX intentionally does not use protobuf `map<>`. It represents mappings as repeated key-value pair messages.

## Practical entry point

A typical load call should be:

```csharp
using var stream = File.OpenRead("model.onnx");
var model = onnx.ModelProto.Deserialize(stream);
```

## Large tensor data

ONNX tensors can store large payloads in fields such as raw data.

Initial generated code likely reads bytes eagerly:

```csharp
public byte[] RawData { get; set; }
```

This is correct but may allocate large buffers.

Future optimization options:

- expose `ReadOnlyMemory<byte>`
- lazy-load selected bytes fields
- stream tensor data into caller-provided buffers
- support a `ProtoReader` variant over `ReadOnlySpan<byte>`

## Unknown fields

ONNX evolves over time. Unknown fields should be skipped, not treated as fatal, as long as their wire type is supported.

## Versioning strategy

Generated ONNX classes are tied to a particular `onnx.proto3` revision.

Recommended repository practice:

1. Commit the source `onnx.proto3` version or reference.
2. Commit generated C# files, or make generation part of build.
3. Keep tests using representative ONNX models.
4. Regenerate when upgrading ONNX schema versions.

## Maps

Do not implement special protobuf `map<>` support solely for ONNX. ONNX uses repeated key-value messages instead.

## Groups

Do not support protobuf groups. They are deprecated and not expected in ONNX.
