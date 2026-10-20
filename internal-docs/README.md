# Design documents

These documents describe how the package and its generator work and why. They
are not work plans: a plan belongs in a pull request or an issue, not here.

| Document | Subject |
|---|---|
| [VISION.md](../VISION.md) | The package purpose, product direction, and decision rules |
| [architecture.md](architecture.md) | Build-time vs runtime dependencies, main components, why generated lite C#, ONNX target |
| [code-generation.md](code-generation.md) | Generated class shape, type mapping, naming, default values, deserializer emission |
| [proto-reader-runtime.md](proto-reader-runtime.md) | `ProtoReader` wire-format primitives, nested-message reads, unknown-field skipping |
| [repeated-fields.md](repeated-fields.md) | Repeated field properties and packed/non-packed scalar parsing |
| [nested-messages.md](nested-messages.md) | `Types` containers and nested type-name normalization |
| [oneof-support.md](oneof-support.md) | Oneof case enums, backing fields, properties, clearing, last-case-wins |
| [onnx-notes.md](onnx-notes.md) | ONNX schema traits, large tensors, unknown fields, versioning, maps, groups |
| [signature-reader.md](signature-reader.md) | Streaming read of graph inputs without loading weights |
| [testing.md](testing.md) | Test layers and focused tests for each protobuf feature |
| [protoc-gen-unity/README.md](../protoc-gen-unity/README.md) | Generator goals and non-goals |
