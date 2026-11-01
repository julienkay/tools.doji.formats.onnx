# Design documents

These documents describe how the package and its generator work and why. They
are not work plans: a plan belongs in a pull request or an issue, not here.

| Document | Subject |
|---|---|
| [VISION.md](../VISION.md) | The package purpose, product direction, and decision rules |
| [architecture.md](architecture.md) | Build-time vs runtime dependencies, main components, why generated lite C#, ONNX target |
| [code-generation.md](code-generation.md) | Generated class shape, naming, enums, nested types, repeated fields, oneofs, parsing |
| [proto-reader-runtime.md](proto-reader-runtime.md) | `ProtoReader` wire-format primitives, limits, errors, unknown-field skipping |
| [native-parser.md](native-parser.md) | Internal, experimental Burst scanner, native field index, ownership, managed conversion and reproducible performance measurements |
| [buffer-parsing.md](buffer-parsing.md) | Direct span parsing, deferred tensor data, decoding into caller storage and external reads |
| [onnx-notes.md](onnx-notes.md) | ONNX schema traits, enum order, negative int32, size limits, schema updates |
| [signature-reader.md](signature-reader.md) | Streaming read of graph inputs without loading weights |
| [testing.md](testing.md) | Test layers and focused tests for each protobuf feature |
| [protoc-gen-unity/README.md](../protoc-gen-unity/README.md) | Generator goals and non-goals |
