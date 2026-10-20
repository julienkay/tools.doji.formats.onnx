# Signature Reader

`OnnxModelSignatureReader` reads the graph inputs of an ONNX model without
deserializing the full `ModelProto`.

Tools that need only input names, element types, and shapes (for example an
import UI) must not load a multi-gigabyte model. The reader streams the wire
format and seeks past every field it does not need.

## Behavior

- Needs a seekable stream. A non-seekable stream throws `ArgumentException`.
- Reads `ModelProto.graph` (field 7). Inside the graph it reads only
  `initializer` names (field 5) and `input` value infos (field 11).
- Skips initializer `raw_data`, nodes, and all other fields with `Seek`, so their
  payload bytes are never read.
- Uses the same `ProtoReader` bounds checks as generated code: a field that runs
  past its message throws `InvalidDataException`. A known field with an
  unexpected wire type is skipped.
- Removes inputs whose name matches an initializer. Before IR version 4, graph
  inputs also list the weights.
- `ElementType` is a `TensorProto.Types.DataType`; `Undefined` when the input is
  not a tensor or declares no type.
- A dimension with neither `dim_value` nor `dim_param` is dynamic and unnamed.
  If both occur, the last one wins (they form a oneof).

## Tests

`Tests/Editor/OnnxModelSignatureReaderTests.cs` builds models in memory. Large
payload tests use a stream that throws if the reader touches a payload byte
range.
