# AGENTS.md

## Repository

This repository contains a build-time protobuf code generator that emits dependency-light C# deserializers for complex `.proto` schemas, with ONNX as the primary target. The generated code and runtime helper are intended for Unity projects, including constrained Unity deployment targets where large runtime dependencies, reflection-heavy code, or ONNX Runtime are undesirable.

## Agent Instructions

- Read [docs/index.md](docs/index.md) before making project-level changes.
- Keep AGENTS.md limited to cross-cutting agent instructions; put feature-specific generator, runtime, and testing details in `docs/`.
- Keep generated runtime/application code dependency-light: no `Google.Protobuf`, `protobuf-net`, or ONNX Runtime dependencies.
- Build-time tooling may depend on `Google.Protobuf` to read `CodeGeneratorRequest` descriptors from `protoc`.
- Put complicated protobuf or generator behavior in the build-time generator, not in the generated runtime helper.
- Preserve explicit generated parsing: prefer `switch(fieldNumber)` deserializers and direct field reads over reflection, dynamic dispatch, or generic runtime metadata.
- When changing parsing behavior, add focused tests for the affected protobuf feature and unknown-field skipping.
- For ONNX-facing behavior, prefer correctness and clear wire-format handling before performance optimizations.
- Keep generated code simple, deterministic, readable, `partial`, and `sealed` by default.
- Unity project: do not run `dotnet build` or compile checks unless explicitly requested.
