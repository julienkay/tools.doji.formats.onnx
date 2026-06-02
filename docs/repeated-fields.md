# Repeated Fields

Repeated fields are central to ONNX. The generator must support repeated messages, strings, bytes, enums, and packed scalar fields.

## Protobuf encodings

A repeated field can appear as multiple tag-value pairs:

```text
[tag][value][tag][value][tag][value]
```

For scalar numeric types, a repeated field can also use packed encoding:

```text
[tag][length][value1][value2][value3]
```

Packed repeated values use wire type `2` because the packed payload is length-delimited.

## C# property shape

Generated repeated fields should be initialized lists:

```csharp
public List<int> Values { get; } = new List<int>();
public List<NodeProto> Node { get; } = new List<NodeProto>();
```

No public setter is needed.

## Packable types

Generator-side helper:

```csharp
static bool IsPackable(FieldDescriptorProto.Types.Type type)
{
    switch (type)
    {
        case FieldDescriptorProto.Types.Type.Double:
        case FieldDescriptorProto.Types.Type.Float:
        case FieldDescriptorProto.Types.Type.Int64:
        case FieldDescriptorProto.Types.Type.Uint64:
        case FieldDescriptorProto.Types.Type.Int32:
        case FieldDescriptorProto.Types.Type.Fixed64:
        case FieldDescriptorProto.Types.Type.Fixed32:
        case FieldDescriptorProto.Types.Type.Bool:
        case FieldDescriptorProto.Types.Type.Uint32:
        case FieldDescriptorProto.Types.Type.Enum:
        case FieldDescriptorProto.Types.Type.Sfixed32:
        case FieldDescriptorProto.Types.Type.Sfixed64:
        case FieldDescriptorProto.Types.Type.Sint32:
        case FieldDescriptorProto.Types.Type.Sint64:
            return true;

        default:
            return false;
    }
}
```

## Generated code for repeated scalar fields

For:

```protobuf
repeated int32 values = 1;
```

Generated parsing case:

```csharp
case 1:
    if (wireType == 2)
    {
        uint len = ProtoReader.ReadVarint32(stream);
        long limit = stream.Position + len;

        while (stream.Position < limit)
            msg.Values.Add((int)ProtoReader.ReadVarint32(stream));
    }
    else
    {
        msg.Values.Add((int)ProtoReader.ReadVarint32(stream));
    }
    break;
```

## Generated code for repeated strings

```csharp
case 2:
    msg.Names.Add(ProtoReader.ReadString(stream));
    break;
```

## Generated code for repeated messages

```csharp
case 3:
    msg.Nodes.Add(NodeProto.Deserialize(new MemoryStream(ProtoReader.ReadBytes(stream))));
    break;
```

## Important validation

When reading packed fields, the generated code should eventually validate that the parser stops exactly at the packed payload limit:

```csharp
if (stream.Position != limit)
    throw new InvalidDataException("Packed field ended at unexpected position.");
```

This matters especially after future changes to fixed-width or bounded readers.
