# Implementation Checklist

Use this checklist when implementing or reviewing the generator.

## Runtime

- [ ] `ProtoReader.ReadVarint32`
- [ ] `ProtoReader.ReadVarint64`
- [ ] `ProtoReader.DecodeZigZag32`
- [ ] `ProtoReader.DecodeZigZag64`
- [ ] `ProtoReader.ReadFixed32`
- [ ] `ProtoReader.ReadFixed64`
- [ ] `ProtoReader.ReadFloat`
- [ ] `ProtoReader.ReadDouble`
- [ ] `ProtoReader.ReadString`
- [ ] `ProtoReader.ReadBytes`
- [ ] `ProtoReader.SkipBytes`
- [ ] `ProtoReader.SkipField`
- [ ] non-seekable stream skipping

## Generator basics

- [ ] reads `CodeGeneratorRequest` from stdin
- [ ] writes `CodeGeneratorResponse` to stdout
- [ ] emits namespace from proto package
- [ ] emits top-level messages
- [ ] emits top-level enums
- [ ] emits deterministic files

## Type mapping

- [ ] double
- [ ] float
- [ ] int32
- [ ] int64
- [ ] uint32
- [ ] uint64
- [ ] sint32
- [ ] sint64
- [ ] fixed32
- [ ] fixed64
- [ ] sfixed32
- [ ] sfixed64
- [ ] bool
- [ ] string
- [ ] bytes
- [ ] enum
- [ ] message

## Message fields

- [ ] scalar properties
- [ ] bytes properties
- [ ] enum properties
- [ ] message properties
- [ ] repeated list properties
- [ ] repeated packed scalar parsing
- [ ] repeated non-packed scalar parsing
- [ ] repeated message parsing
- [ ] unknown-field skipping

## Nested declarations

- [ ] nested messages under `Types`
- [ ] nested enums under `Types`
- [ ] recursive nested message generation
- [ ] type-name normalization for nested references

## Oneof

- [ ] oneof enum generation
- [ ] case field generation
- [ ] backing fields
- [ ] typed properties
- [ ] default getter behavior
- [ ] clear method
- [ ] deserializer assigns through property
- [ ] last-case-wins behavior

## ONNX

- [ ] parses `onnx.proto3`
- [ ] compiles generated ONNX classes
- [ ] parses a small `.onnx` model
- [ ] validates graph inputs/outputs
- [ ] validates tensor metadata
- [ ] validates type information
