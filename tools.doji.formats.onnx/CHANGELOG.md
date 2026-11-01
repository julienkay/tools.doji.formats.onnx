# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Direct `ReadOnlySpan<byte>` parsing and `ModelProto.Load`, preserving the original stream parser.
- `OnnxModelData`: managed metadata with deferred tensor data. `TryGetData` finds the data of any `TensorProto`; `TryGetRawBytes` borrows `raw_data` without a copy; `DecodeTo` writes any inline encoding in the `raw_data` layout into a `Span<byte>`; `OnnxExternalDataReader` reads external data with 64-bit offsets into a `Span<byte>` or `byte[]`, opening each file once per model; `ReadExternalTo` reads a single tensor.
- Full-content benchmark digests, explicit byte-array/file-loading measurements and a reproducible IL2CPP player harness.
- Internal, experimental `Doji.Onnx.Burst` assembly with a Burst native parser, kept for benchmarks and comparison. It is not public API.
- Synthetic large-file benchmarks, malformed-input tests and an independent Google.Protobuf conformance corpus generator.

## [1.0.0] - 2026-10-20

### Added

- Generated, dependency-free deserializers for the ONNX protobuf schema (`onnx.proto3`): `sealed partial` message classes, enums with their schema values, and oneofs.
- `ModelProto.Deserialize(Stream)` and `MergeFrom(Stream, long end)` on every message. Nested messages are parsed in place without copying.
- `ProtoReader`: wire-format primitives with bounds checks, so corrupt lengths throw `InvalidDataException` instead of over-reading or over-allocating.
- `OnnxModelSignatureReader`: read graph inputs and shapes from a model stream without loading weights or node payloads.
