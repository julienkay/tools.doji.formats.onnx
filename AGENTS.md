# AGENTS.md

## Project Intent

This repository contains the Unity package `tools.doji.formats.onnx`, the
build-time generator `protoc-gen-unity`, and the companion project `Onnx`.

Dependency-free ONNX parsing for Unity, generated from `onnx.proto3`.

Unity 6000.6 for development; the package supports 6000.3 LTS and later.

## Package Direction

- Follow `VISION.md` for durable product direction, scope and the decision test.
- No runtime dependency on `Google.Protobuf`, `protobuf-net`, or ONNX Runtime. Only the generator may use `Google.Protobuf`.
- Change generated code through the generator, never by hand in `Onnx.cs`. Put complex protobuf behavior in the generator, not in `ProtoReader`.
- Generated parsing stays explicit: `switch (fieldNumber)` and direct field reads; no reflection or runtime schema metadata. Generated types are `partial` and `sealed`.
- `tools.doji.onnx-model-loader` compiles internal copies of `Onnx.cs` and `ProtoReader.cs`. After changing either (or the generator), run `tools/sync-onnx-parser/sync.sh` in that repository.
- Correct wire-format handling comes before performance. Each parsing change gets a focused test, including unknown-field skipping.
- The package is in active development. Prefer the current design over backwards compatibility.
- Keep documentation about the current design and behavior. Update it with the code; remove temporary notes once the work they track is done.

## Source Of Truth

Prefer these locations:

- repository root: orient from the repository root for searches, docs, and cross-package work; from this companion Unity project working directory, the repository root is `../..`
- `tools.doji.formats.onnx/`: local package under development
  - `Runtime`: generated `Onnx.cs`, `ProtoReader`, `OnnxModelSignatureReader`
  - `Tests/Editor`: EditMode tests with synthetic protobuf streams
- `protoc-gen-unity/`: build-time protoc plugin (.NET)
- `onnx/onnx.proto3`: source schema
- `internal-docs/`: design notes for maintainers; `internal-docs/README.md` indexes them. Read the topic doc before a change to generation, wire-format parsing, or streaming readers.
- `projects/Onnx/Assets`: companion-project assets and the generator Editor utility

Prefer working in the package folder when functionality is package-owned.

## Conventions

When adding code:

- organize scripts by task area; prefer colocated or clearly scoped folders such as docs-, tooling-, or workflow-specific script locations over a shared miscellaneous scripts bucket
