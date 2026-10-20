# tools.doji.formats.onnx

Reads ONNX model files in Unity without a protobuf library or ONNX Runtime.
Works on every Unity platform, including IL2CPP and Web builds.

The package contains C# deserializers generated from `onnx.proto3` and a small
wire-format helper, `ProtoReader`. It only reads; it does not write or edit
ONNX files, and it does not run models.

## Read a whole model

```csharp
using Doji.ONNX;

using var stream = File.OpenRead("model.onnx");
ModelProto model = ModelProto.Deserialize(stream);

Debug.Log($"IR {model.IrVersion}, {model.ProducerName} {model.ProducerVersion}");
foreach (NodeProto node in model.Graph.Node)
    Debug.Log($"{node.OpType}: {string.Join(", ", node.Input)} -> {string.Join(", ", node.Output)}");
```

`Deserialize` loads every field into memory, including tensor `RawData`, so it
needs about as much memory as the file size. A non-seekable stream is copied into
memory first.

## Read only the inputs

`OnnxModelSignatureReader` reads the graph inputs (name, element type, shape)
and seeks past weights and nodes. It touches a few kilobytes even in a
multi-gigabyte model.

```csharp
OnnxModelSignature signature = OnnxModelSignatureReader.ReadSignature("model.onnx");
foreach (OnnxModelInputSignature input in signature.Inputs)
{
    var dims = input.Dimensions.Select(d => d.DimValue?.ToString() ?? d.DimParam ?? "?");
    Debug.Log($"{input.Name}: {input.ElementType} [{string.Join(", ", dims)}]");
}
```

Inputs that are backed by an initializer are left out.

## Generated types

- One `sealed partial` class per ONNX message in namespace `Doji.ONNX`, for
  example `ModelProto`, `GraphProto`, `NodeProto`, `TensorProto`.
- Nested types and enums are in a `Types` class:
  `TensorProto.Types.DataType`, `TypeProto.Types.Tensor`.
- Unset strings, byte arrays, and messages are `null`. Repeated fields are
  empty lists. Oneofs expose a `...Case` property.
- `TensorProto.DataType` is an `int`, as in the schema. Cast it to
  `TensorProto.Types.DataType`.
- `MergeFrom(stream, end)` reads one message from a seekable stream up to an
  absolute position. Use it with `ProtoReader` to write your own streaming
  reader that skips what it does not need.

## Errors

Malformed data throws `InvalidDataException` (for example a length that runs
past its message) or `EndOfStreamException` (the file ends early). Unknown
fields from newer ONNX versions are skipped.

## Limits

- Protobuf files are at most 2 GB. For larger models, ONNX stores tensors in
  external files; the package reads the `ExternalData` entries but does not
  open those files.
- No serialization, JSON, or reflection API.
