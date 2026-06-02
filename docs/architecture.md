# Architecture

This project generates dependency-light C# protobuf deserializers, with ONNX as the primary target schema.

## Goals

- Generate plain C# model classes from `.proto` files.
- Support protobuf deserialization for ONNX `.onnx` files.
- Keep generated code usable in constrained C# environments.
- Ship only a tiny helper runtime, such as `ProtoReader`.
- Avoid requiring ONNX Runtime just to read model metadata.

## Non-goals

- Reimplement the full `Google.Protobuf` runtime API.
- Preserve binary compatibility with official generated C# classes.
- Support every historical protobuf feature, especially deprecated `group` fields.
- Implement protobuf text format, JSON format, descriptors, reflection, or dynamic messages.

## High-level flow

```text
onnx.proto3
   |
   v
protoc
   |
   v
CodeGeneratorRequest
   |
   v
protoc-gen-csharp-lite
   |
   v
Generated C# model classes
   |
   v
Generated code + ProtoReader
   |
   v
Deserialize .onnx files without Google.Protobuf at runtime
```

## Build-time vs runtime dependencies

The build-time plugin can use `Google.Protobuf` because protoc plugin requests are themselves protobuf messages.

The runtime code must not use `Google.Protobuf`.

This split is the key design:

| Component | May depend on Google.Protobuf? | Reason |
|---|---:|---|
| protoc plugin | Yes | Build-time only; reads descriptors |
| generated C# models | No | Shipped with application |
| `ProtoReader` helper | No | Shipped with application |
| tests comparing official output | Yes | Test-only dependency is acceptable |

## Main components

### `ProtocGenCSharpLite`

A command-line program invoked by `protoc`.

Responsibilities:

- read `CodeGeneratorRequest` from stdin
- inspect `FileDescriptorProto`, `DescriptorProto`, `EnumDescriptorProto`, and fields
- generate C# files
- write `CodeGeneratorResponse` to stdout

### Generated model classes

Each protobuf message becomes a C# class with:

- scalar properties
- repeated list properties
- nested `Types` class for nested declarations
- oneof enum/case/backing fields/properties
- static `Deserialize(Stream)` method

### `ProtoReader`

A small runtime helper that implements protobuf wire-format primitives:

- varint decoding
- zig-zag decoding
- fixed32/fixed64 decoding
- float/double decoding
- length-delimited string and bytes
- unknown-field skipping

## Why not use official C# output?

The official `protoc --csharp_out` output is excellent, but generated classes depend on `Google.Protobuf`.

This project trades completeness and official runtime compatibility for:

- smaller dependency surface
- generated direct deserialization code
- simpler deployment in constrained environments

## Why still use protoc?

Parsing `.proto` files correctly is a large task. Protoc already knows how to parse and resolve schemas. A custom plugin receives normalized descriptors and avoids implementing a proto parser.

## ONNX compatibility target

ONNX `.onnx` files are protobuf binary files using `onnx.proto3`.

The practical ONNX feature set includes:

- proto3 syntax
- enums
- messages
- nested messages
- nested enums
- repeated fields
- oneofs
- bytes
- scalar numeric fields
- no protobuf `map<>`
- no protobuf `group`
