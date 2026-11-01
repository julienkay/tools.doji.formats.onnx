# tools.doji.formats.onnx

Reads ONNX model files in Unity without a protobuf library or ONNX Runtime.
Works on every Unity platform, including IL2CPP and Web builds.

The package contains C# deserializers generated from `onnx.proto3` and a small
wire-format helper, `ProtoReader`. It only reads; it does not write or edit
ONNX files, and it does not run models.

## Choose a reader

| You need | Use | Memory |
|---|---|---|
| Tensor data in your own storage, for example an inference engine's weights | `OnnxModelData` | The file buffer. Raw tensor data is borrowed, not copied. |
| A complete `ModelProto` from a file | `ModelProto.Deserialize(Stream)` | About the file size |
| A complete `ModelProto` from bytes in memory | `ModelProto.Deserialize(ReadOnlySpan<byte>)` | The input plus a copy of the tensor data |
| Only the graph inputs | `OnnxModelSignatureReader` | A few kilobytes |

## Read a whole model

From a file, use the stream parser. It reads `raw_data` directly into each
tensor's `RawData` array, so it needs about as much memory as the file:

```csharp
using Doji.ONNX;

using var stream = File.OpenRead("model.onnx");
ModelProto model = ModelProto.Deserialize(stream);

Debug.Log($"IR {model.IrVersion}, {model.ProducerName} {model.ProducerVersion}");
foreach (NodeProto node in model.Graph.Node)
    Debug.Log($"{node.OpType}: {string.Join(", ", node.Input)} -> {string.Join(", ", node.Output)}");
```

A non-seekable stream is copied into memory first.

When the bytes are already in memory, for example after a download, use the
span parser. It decodes strings without a temporary array and copies packed
values in bulk, so it is faster for graphs with many nodes and for tensors in
typed fields such as `float_data`:

```csharp
ModelProto model = ModelProto.Deserialize(bytes.AsSpan());
```

The span parser copies each tensor's `RawData` out of the input, so the input
and the copies are in memory at the same time. `ModelProto.Load(path)` reads
the whole file and then calls the span parser. For a file where most bytes are
`raw_data`, which is typical of exported models, it is slower than the stream
parser and needs about twice the file size in memory.

## Load tensor data into your own storage

`OnnxModelData` parses the model metadata and leaves tensor data in the input
buffer. Use it when tensor bytes go straight to their final storage, for
example an inference engine's weight arrays:

```csharp
OnnxModelData data = OnnxModelData.Load("model.onnx");
ModelProto model = data.Model; // tensor RawData is null, typed data lists are empty
using var external = new OnnxExternalDataReader(modelDirectory);

foreach (TensorProto initializer in model.Graph.Initializer)
{
    if (!data.TryGetData(initializer, out OnnxTensorData tensor)) continue;
    if (tensor.IsExternal)
    {
        var bytes = new byte[tensor.GetExternalRange().Length.Value];
        external.Read(tensor, bytes);
    }
    else if (tensor.TryGetRawBytes(out ArraySegment<byte> raw))
    {
        // No copy: the segment points into the loaded file buffer.
    }
    else
    {
        var bytes = new byte[tensor.DecodedByteLength];
        tensor.DecodeTo(bytes); // float_data, int32_data, int64_data, ...
    }
}
```

`TryGetData` finds the data of any `TensorProto` in `Model`, including
`Constant` node values and sparse tensors. `DecodeTo` and `ReadExternalTo`
write into any `Span<byte>`: a managed array, a `NativeArray` or memory from
`GraphicsBuffer.LockBufferForWrite`.

Decoded data has the `raw_data` layout: row-major, little-endian elements, and
4-bit types packed two per byte. `int32_data` values are narrowed to the element
size of the data type (for example `FLOAT16` to 2 bytes). A tensor that stores
data in more than one field, or in a field that does not match its data type,
throws `InvalidDataException`. String tensors have no `raw_data` layout; read
their `string_data` payloads through `Payloads` and `GetEncodedPayload`.

Raw segments and payloads borrow the input. Do not change the input while you
use them. A segment keeps the whole input alive. Segment offsets are not aligned
to the element size.

`OnnxExternalDataReader` reads stored bytes without conversion. It opens each
external file once and reuses it for every tensor in that file; dispose it to
close the files. Locations must be relative paths inside the model directory.
Offsets are 64-bit, and `tensorByteOffset` lets you read a tensor larger than
one destination in chunks. Prefer the `byte[]` overloads on Mono, where
`Stream.Read(Span<byte>)` copies through a temporary buffer.
`OnnxTensorData.ReadExternalTo` reads one tensor and opens the file for that
call only.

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
  external files. `ModelProto` parsers read the `ExternalData` entries but do
  not open those files; `OnnxExternalDataReader` reads them.
- No serialization, JSON, or reflection API.
