# ONNX Format

## Purpose

ONNX Format reads ONNX files in Unity without a protobuf library or ONNX Runtime.
It works on every Unity platform, including IL2CPP and Web builds.

A code generator (`protoc-gen-unity`) turns `onnx.proto3` into plain C#
deserializers. A small runtime helper (`ProtoReader`) reads the protobuf wire
format.

## Users

Developers of Unity packages and tools that read ONNX models: model loaders,
import UIs, and model managers such as `tools.doji.model-hub` and
`tools.doji.onnx-model-loader`.

## Principles

- **No runtime dependencies.** Do not depend on `Google.Protobuf`,
  `protobuf-net`, or ONNX Runtime. Only the build-time generator may use
  `Google.Protobuf`. The package has no dependencies. An experimental Burst
  parser lives in the separate, unreleased `tools.doji.formats.onnx.burst`
  package for reference and benchmarks.
- **Explicit, generated code.** Parse with `switch` statements and direct
  field reads. No reflection or runtime schema metadata. Generated code stays
  simple, deterministic, and readable.
- **Read only what you need.** Models can be many gigabytes. Streaming
  readers such as `OnnxModelSignatureReader` seek past payloads they do not
  return. Their memory use depends on the returned metadata, not on the file
  size.
- **Correct wire format first.** Handle every wire type and skip unknown
  fields. Optimize only after a test covers the behavior.
- **Fix it in the generator.** Change generated behavior in the generator,
  not by hand in `Onnx.cs`.
- **Test each protobuf feature.** Each parsing change gets a focused test,
  including unknown-field skipping.

## Out of scope

- Running models or converting them to Unity Inference Engine (Sentis).
  `tools.doji.onnx-model-loader` does that.
- Writing or editing ONNX files.
- General protobuf support for schemas other than ONNX.

## Decision test

Does the change help Unity code read ONNX files correctly, on any platform,
without new dependencies? If not, do not make the change.
