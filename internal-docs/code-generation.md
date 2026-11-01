# Code Generation

`protoc-gen-unity/Program.cs` turns proto3 descriptors into C#. Change
generated behavior here, then regenerate `Onnx.cs` (see
[protoc-gen-unity/README.md](../protoc-gen-unity/README.md)).

The same invocation emits `tools.doji.formats.onnx.burst/Runtime/OnnxNative.cs` through
`NativeFileGenerator.cs`. It generates one explicit `switch (fieldNumber)` per
message, dispatches known fields to native wire primitives, and emits managed
materializers using the original property setters (including oneof setters).
All outputs must be regenerated together. Schema relationships remain in
generated code, with no runtime descriptors or reflection. See
[native-parser.md](native-parser.md).

`SpanFileGenerator.cs` emits a separate `OnnxSpan.cs` partial file with direct
`ReadOnlySpan<byte>` deserialization. It shares the original message types,
setters and oneof rules, leaving `Onnx.cs` untouched. Packed fixed-width values
use `MemoryMarshal.Cast` and bulk list append, with explicit big-endian handling.
Generated tensor cases can validate and capture payload ranges instead of
materializing values when invoked through `OnnxModelData`. Schema decisions
about which tensor fields can be deferred stay in the generator. See
[buffer-parsing.md](buffer-parsing.md).

## Rules

- Output is deterministic and uses `\n` line endings on every OS.
- Proto declaration order is kept.
- No reflection, no runtime schema metadata. Parsing is a `switch` on the field
  number with direct reads.
- Unsupported schema features fail generation with a protoc error: proto2
  files, groups, `map<>` fields, proto3 `optional` fields, and enum values whose
  C# names collide.

## Names

| Proto | C# |
|---|---|
| package `onnx` | namespace `Doji.ONNX` |
| field `elem_type` | property `ElemType` (C# keywords get `@`) |
| enum value `FLOAT8E4M3FN` | `Float8e4m3fn` |
| enum value `IR_VERSION_2017_10_10` | `IrVersion20171010` |
| nested `TypeProto.Tensor` | `TypeProto.Types.Tensor` |

Type references come from a symbol table built from every file in the request
(`TypeNameMap`), keyed by the fully qualified proto name such as
`.onnx.TypeProto.Tensor`. Generated code writes them with `global::` so a
property name never shadows a type name.

## Enums

Every member has its explicit schema value, so declaration order does not
matter (`AttributeType.SparseTensor = 11` is declared before `Floats = 6`).
Top-level enums (`Version`, `OperatorStatus`) are generated in the namespace;
nested enums go into the message's `Types` class.

Enum fields are read as `int32`. A value the enum does not declare is kept as
its number, as in other proto3 runtimes.

## Messages

```csharp
public sealed partial class GraphProto
{
    public static partial class Types { /* nested messages and enums */ }

    public string Name { get; set; }
    public List<NodeProto> Node { get; } = new List<NodeProto>();

    public static GraphProto Deserialize(Stream stream);
    public void MergeFrom(Stream stream, long end);
}
```

- Classes are `sealed partial`: maintainers and consumers in the same assembly
  can add members, nobody inherits.
- All generated types are `public`.
- Singular fields are get/set properties. Unset strings, bytes, and messages
  are `null`; unset numbers and enums are `0`.
- Repeated fields are get-only lists, created empty.

## Parsing

`Deserialize(Stream)` reads from the current position to the end of the
stream. It copies a non-seekable stream into memory first
(`ProtoReader.EnsureSeekable`), then calls `MergeFrom(stream, stream.Length)`.

`MergeFrom(stream, end)` reads fields until the absolute position `end`:

```csharp
switch (fieldNumber)
{
    case 2 when wireType == 2:
        Name = ProtoReader.ReadString(stream, end);
        break;
    case 1 when wireType == 2:
    {
        long fieldEnd = ProtoReader.ReadLengthDelimitedEnd(stream, end);
        var item = new NodeProto();
        item.MergeFrom(stream, fieldEnd);
        Node.Add(item);
        break;
    }
    default:
        ProtoReader.SkipField(stream, wireType, end);
        break;
}
```

- Each case matches the field number and the expected wire type. A known field
  with another wire type falls through to `default` and is skipped, like an
  unknown field.
- Nested messages parse in place on the same stream, bounded by `fieldEnd`.
  Nothing is copied into a temporary buffer.
- After the loop, `ProtoReader.ExpectEnd` throws if a field ran past `end`.
- A singular message field that occurs twice is merged, as protobuf requires:
  `(Graph ??= new GraphProto()).MergeFrom(stream, fieldEnd)`.
- Scalars follow "last value wins".

### Repeated scalars

Proto3 writers pack repeated scalars, but parsers must accept both forms, so
every packable field gets two cases:

- wire type 2 (packed): read values until the packed run ends. For fixed-size
  types the run length must be a multiple of the value size; the list capacity
  grows once for the whole run.
- the scalar wire type (unpacked): add one value.

Repeated strings, bytes, and messages are never packed.

### Oneofs

A oneof `value` generates a `ValueOneofCase` enum (members use field numbers),
a `ValueCase` property, one backing field per member, and `ClearValue()`.
Setting a member clears the others; reading an inactive member returns its
default (`""` for strings). On the wire the last member wins. A message member
that repeats while it is active is merged.

## Read expressions

| Proto type | Wire type | Read |
|---|---|---|
| `int32`, enum | 0 | `ReadInt32` (accepts the 10-byte negative form) |
| `int64` | 0 | `ReadInt64` |
| `uint32`, `uint64` | 0 | `ReadVarint32`, `ReadVarint64` |
| `sint32`, `sint64` | 0 | `DecodeZigZag32/64` of the varint |
| `bool` | 0 | `ReadBool` |
| `fixed32`, `sfixed32`, `float` | 5 | `ReadFixed32`, cast, `ReadFloat` |
| `fixed64`, `sfixed64`, `double` | 1 | `ReadFixed64`, cast, `ReadDouble` |
| `string`, `bytes` | 2 | `ReadString(stream, end)`, `ReadBytes(stream, end)` |
| message | 2 | `MergeFrom` bounded by `ReadLengthDelimitedEnd` |
