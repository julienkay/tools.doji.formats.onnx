# Documentation Index

This directory documents the build-time protobuf generator, the small generated-code runtime, and ONNX-specific parsing requirements.

## Documentation Maintenance

- Keep root `AGENTS.md` focused on durable, cross-cutting instructions for agents.
- Put feature-specific behavior, examples, implementation sketches, and testing details in the matching document in this directory.
- When adding or changing generator behavior, update the relevant topic document and add or adjust entries in [Implementation Checklist](implementation-checklist.md) when the behavior is checklist-worthy.
- When adding a new documentation topic, link it from this index and place it in the recommended reading order if future project-level changes should consider it.

## Recommended Reading Order

1. [Architecture](architecture.md) - Start here for the project shape, dependency boundaries, and high-level generation flow.
2. [Code Generation](code-generation.md) - Generated C# class shape, type mapping, naming, default values, and deserializer emission.
3. [ProtoReader Runtime](proto-reader-runtime.md) - Runtime wire-format primitives used by generated deserializers.
4. [Repeated Fields](repeated-fields.md) - Repeated field property shape and packed/non-packed scalar parsing.
5. [Nested Messages and Nested Enums](nested-messages.md) - `Types` container generation and nested type-name normalization.
6. [Oneof Support](oneof-support.md) - Oneof case enums, backing fields, typed properties, clearing, and deserializer wiring.
7. [ONNX Notes](onnx-notes.md) - ONNX protobuf characteristics, practical loading, maps, groups, large tensors, and versioning.
8. [Signature Reader](signature-reader.md) - Streaming read of ONNX graph inputs without loading weights.
9. [Testing Guide](testing.md) - Runtime, schema, comparison, ONNX fixture, oneof, repeated, nested, and unknown-field tests.
10. [Implementation Checklist](implementation-checklist.md) - Feature checklist for runtime, generator, type mapping, fields, nesting, oneof, and ONNX work.

## Documents

| Document | Covers |
|---|---|
| [architecture.md](architecture.md) | Build-time vs runtime dependencies, main components, why generated lite C# instead of official output, and ONNX target compatibility. |
| [code-generation.md](code-generation.md) | Generated message shape, protobuf-to-C# type mapping, type-name normalization, scalar reading, repeated element reading, naming helpers, and default values. |
| [proto-reader-runtime.md](proto-reader-runtime.md) | Wire types, minimal `ProtoReader` implementation, endian handling, nested-message byte reading, unknown-field skipping, and unsupported wire types. |
| [repeated-fields.md](repeated-fields.md) | Repeated field encodings, list property shape, packable protobuf types, generated parsing for repeated scalars, strings, and messages, plus validation notes. |
| [nested-messages.md](nested-messages.md) | Descriptor representation, generated nested C# shape, recursive message generation, nested reference normalization, and known caveats. |
| [oneof-support.md](oneof-support.md) | Generated oneof API shape, helper generation, oneof field lookup, reference-like fields, deserialize assignment behavior, and last-case-wins semantics. |
| [onnx-notes.md](onnx-notes.md) | ONNX schema traits, example load entry point, large tensor data tradeoffs, unknown fields, schema versioning, maps, and groups. |
| [signature-reader.md](signature-reader.md) | Streaming graph input reader, skipped fields, initializer filtering, and its tests. |
| [testing.md](testing.md) | Recommended test layers and focused tests for oneof, packed repeated fields, nested messages, and unknown fields. |
| [implementation-checklist.md](implementation-checklist.md) | Practical checklist for implementing or reviewing the runtime and generator. |

## Topic Map

| Topic | Primary Docs |
|---|---|
| Runtime dependency boundary | [Architecture](architecture.md), [ProtoReader Runtime](proto-reader-runtime.md) |
| Generated class structure | [Code Generation](code-generation.md), [Nested Messages and Nested Enums](nested-messages.md), [Oneof Support](oneof-support.md) |
| Wire-format parsing | [ProtoReader Runtime](proto-reader-runtime.md), [Repeated Fields](repeated-fields.md), [Testing Guide](testing.md) |
| ONNX compatibility | [ONNX Notes](onnx-notes.md), [Architecture](architecture.md), [Implementation Checklist](implementation-checklist.md) |
| Correctness testing | [Testing Guide](testing.md), [Implementation Checklist](implementation-checklist.md) |
