# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-10-20

### Added

- Generated, dependency-free deserializers for the ONNX protobuf schema (`onnx.proto3`): `sealed partial` message classes, enums with their schema values, and oneofs.
- `ModelProto.Deserialize(Stream)` and `MergeFrom(Stream, long end)` on every message. Nested messages are parsed in place without copying.
- `ProtoReader`: wire-format primitives with bounds checks, so corrupt lengths throw `InvalidDataException` instead of over-reading or over-allocating.
- `OnnxModelSignatureReader`: read graph inputs and shapes from a model stream without loading weights or node payloads.
