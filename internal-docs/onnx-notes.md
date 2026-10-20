# ONNX Notes

ONNX `.onnx` files are protobuf binary files of `onnx.ModelProto`, defined in
`onnx/onnx.proto3`.

## Schema features ONNX uses

- proto3 syntax, one package (`onnx`)
- top-level messages (`ModelProto`, `GraphProto`, `NodeProto`, `TensorProto`)
  and top-level enums (`Version`, `OperatorStatus`)
- nested messages (`TypeProto.Tensor`) and nested enums (`TensorProto.DataType`)
- repeated fields, packed scalars, oneofs, bytes

ONNX does not use `map<>` (it uses repeated key-value messages such as
`StringStringEntryProto`), groups, or proto3 `optional`. The generator rejects
those features rather than half-supporting them.

## Enum values are not in declaration order

`AttributeProto.AttributeType` declares `SPARSE_TENSOR = 11` and
`TYPE_PROTO = 13` before `FLOATS = 6`. Generated enums therefore always carry
explicit values.

## Negative int32 values

`TensorProto.int32_data` stores int8, int16, int32, uint8, uint16, bool,
float16, and bfloat16 tensors. Negative values occur in real models, and
protobuf writes them as 10-byte varints. See
[proto-reader-runtime.md](proto-reader-runtime.md).

## Size

Protobuf limits a serialized message to 2 GB. Larger models keep tensor data in
external files (`TensorProto.data_location == External`, with `external_data`
entries). The package parses those entries but does not open the external
files.

`ModelProto.Deserialize` reads every field into memory, including
`raw_data` byte arrays, so memory use is about the size of the file. Use a
streaming reader such as `OnnxModelSignatureReader` when only metadata is
needed.

## Updating the schema

`onnx/onnx.proto3` is a copy of the upstream schema. To update it, replace the
file, regenerate `Onnx.cs`, and run the tests. A regenerated file that does not
compile usually means a name collision or an unsupported feature; fix it in the
generator.
