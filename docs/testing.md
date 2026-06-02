# Testing Guide

Testing should cover both protobuf wire-format correctness and ONNX-specific behavior.

## Recommended test layers

### 1. Runtime primitive tests

Test `ProtoReader` directly:

- varint32
- varint64
- malformed varints
- zig-zag decoding
- fixed32
- fixed64
- float
- double
- strings
- bytes
- skipping unknown fields

### 2. Small schema tests

Create small `.proto` files that exercise individual features:

- scalar fields
- repeated scalar fields
- packed repeated scalar fields
- repeated messages
- nested messages
- nested enums
- oneof fields
- bytes fields
- unknown fields

### 3. Comparison tests

For test-only code, generate official C# classes with `Google.Protobuf` and compare selected parsed values against the lite generated classes.

### 4. ONNX fixture tests

Use small ONNX models and validate:

- model IR version
- producer name/version
- graph name
- graph inputs
- graph outputs
- node count
- initializer tensor metadata
- tensor raw data lengths
- type information

## Oneof tests

Test that last case wins:

```protobuf
message Example {
  oneof payload {
    int32 i = 1;
    string s = 2;
  }
}
```

Wire data containing `i` then `s` should result in:

```csharp
msg.PayloadCase == Example.PayloadOneofCase.S
msg.S == "..."
msg.I == 0
```

## Repeated packed tests

Ensure both forms are accepted:

```protobuf
repeated int32 values = 1;
```

Test:

```text
[tag][value][tag][value]
```

and:

```text
[tag][length][value][value]
```

## Nested message tests

Example schema:

```protobuf
message Outer {
  message Inner {
    int32 value = 1;
  }

  Inner inner = 1;
}
```

Expected generated type reference:

```csharp
Outer.Types.Inner
```

## Unknown field tests

Create a payload with a known field plus an unknown field:

```text
field 1: known int32
field 99: unknown string
```

Generated parser should skip field 99 and still parse field 1.
