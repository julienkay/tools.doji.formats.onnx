# Signature Reader

`OnnxModelSignatureReader` reads the graph inputs of an ONNX model without deserializing the full `ModelProto`.

Tools that only need input names, element types, and shapes (for example an import UI) must not load a multi-gigabyte model. The reader streams the wire format and seeks past every field it does not need.

## Behavior

- Requires a seekable stream. A non-seekable stream throws `InvalidDataException`.
- Reads `ModelProto.graph` (field 7). Inside the graph it reads only `initializer` names (field 5) and `input` value infos (field 11).
- Skips initializer `raw_data`, nodes, and all other fields with `Seek`, so their payload bytes are never read.
- Removes inputs whose name matches an initializer. Older ONNX exports list weights as graph inputs.
- A dimension with neither `dim_value` nor `dim_param` is dynamic and unnamed.

## Tests

`Tests/Editor/OnnxModelSignatureReaderTests.cs` builds models in memory. Large payload tests use a stream that throws if the reader touches a payload byte range.
