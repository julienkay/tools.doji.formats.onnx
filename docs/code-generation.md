# Code Generation

This document describes the generated C# shape and the generator helper methods.

## Generation rules

- Generate deterministic output.
- Preserve proto declaration order where practical.
- Generate one C# namespace from the proto package.
- Generate one C# class per protobuf message.
- Generate one C# enum per protobuf enum.
- Use `partial` classes so maintainers can add hand-written helpers.
- Use `sealed` classes by default unless inheritance is explicitly needed.
- Avoid reflection and dynamic dispatch in generated code.
- Prefer generated `switch(fieldNumber)` parsing code over generic runtime abstractions.
- Keep wire-format behavior explicit in generated code.

## Message shape

A generated message should look roughly like this:

```csharp
public sealed partial class Person
{
    public int Id { get; set; }
    public string Name { get; set; } = "";

    public static Person Deserialize(Stream stream)
    {
        var msg = new Person();

        while (stream.Position < stream.Length)
        {
            uint tag = ProtoReader.ReadVarint32(stream);
            int field = (int)(tag >> 3);
            int wireType = (int)(tag & 7);

            switch (field)
            {
                case 1:
                    msg.Id = (int)ProtoReader.ReadVarint32(stream);
                    break;

                case 2:
                    msg.Name = ProtoReader.ReadString(stream);
                    break;

                default:
                    ProtoReader.SkipField(stream, wireType);
                    break;
            }
        }

        return msg;
    }
}
```

## Type mapping

Generator-side helper:

```csharp
static string MapType(FieldDescriptorProto.Types.Type type, string typeName)
{
    switch (type)
    {
        case FieldDescriptorProto.Types.Type.Double: return "double";
        case FieldDescriptorProto.Types.Type.Float: return "float";
        case FieldDescriptorProto.Types.Type.Int32: return "int";
        case FieldDescriptorProto.Types.Type.Int64: return "long";
        case FieldDescriptorProto.Types.Type.Uint32: return "uint";
        case FieldDescriptorProto.Types.Type.Uint64: return "ulong";
        case FieldDescriptorProto.Types.Type.Sint32: return "int";
        case FieldDescriptorProto.Types.Type.Sint64: return "long";
        case FieldDescriptorProto.Types.Type.Fixed32: return "uint";
        case FieldDescriptorProto.Types.Type.Fixed64: return "ulong";
        case FieldDescriptorProto.Types.Type.Sfixed32: return "int";
        case FieldDescriptorProto.Types.Type.Sfixed64: return "long";
        case FieldDescriptorProto.Types.Type.Bool: return "bool";
        case FieldDescriptorProto.Types.Type.String: return "string";
        case FieldDescriptorProto.Types.Type.Bytes: return "byte[]";
        case FieldDescriptorProto.Types.Type.Enum:
        case FieldDescriptorProto.Types.Type.Message:
            return NormalizeTypeName(typeName);
        default:
            throw new NotSupportedException($"Unsupported protobuf type: {type}");
    }
}
```

## Type-name normalization

Nested protobuf type names arrive as fully-qualified proto names such as:

```text
.onnx.TypeProto.Tensor
```

Generated C# uses a `Types` container:

```text
onnx.TypeProto.Types.Tensor
```

Basic helper:

```csharp
static string NormalizeTypeName(string typeName)
{
    if (string.IsNullOrEmpty(typeName))
        return "object";

    typeName = typeName.TrimStart('.');

    var parts = typeName.Split('.');
    if (parts.Length <= 2)
        return typeName;

    string ns = parts[0];
    string root = parts[1];
    string nested = string.Join(".", parts.Skip(2));

    return $"{ns}.{root}.Types.{nested}";
}
```

This simple implementation assumes a one-part proto package such as `onnx`. If the generator later supports arbitrary multi-part packages, it should use descriptor symbol tables rather than guessing from string segments.

## Reading one value

Generator-side helper:

```csharp
static string SingleReadExpr(FieldDescriptorProto field)
{
    switch (field.Type)
    {
        case FieldDescriptorProto.Types.Type.Int32:
            return "(int)ProtoReader.ReadVarint32(stream)";
        case FieldDescriptorProto.Types.Type.Int64:
            return "(long)ProtoReader.ReadVarint64(stream)";
        case FieldDescriptorProto.Types.Type.Uint32:
            return "ProtoReader.ReadVarint32(stream)";
        case FieldDescriptorProto.Types.Type.Uint64:
            return "ProtoReader.ReadVarint64(stream)";
        case FieldDescriptorProto.Types.Type.Sint32:
            return "ProtoReader.DecodeZigZag32(ProtoReader.ReadVarint32(stream))";
        case FieldDescriptorProto.Types.Type.Sint64:
            return "ProtoReader.DecodeZigZag64(ProtoReader.ReadVarint64(stream))";
        case FieldDescriptorProto.Types.Type.Bool:
            return "ProtoReader.ReadVarint32(stream) != 0";
        case FieldDescriptorProto.Types.Type.String:
            return "ProtoReader.ReadString(stream)";
        case FieldDescriptorProto.Types.Type.Bytes:
            return "ProtoReader.ReadBytes(stream)";
        case FieldDescriptorProto.Types.Type.Float:
            return "ProtoReader.ReadFloat(stream)";
        case FieldDescriptorProto.Types.Type.Double:
            return "ProtoReader.ReadDouble(stream)";
        case FieldDescriptorProto.Types.Type.Fixed32:
            return "ProtoReader.ReadFixed32(stream)";
        case FieldDescriptorProto.Types.Type.Fixed64:
            return "ProtoReader.ReadFixed64(stream)";
        case FieldDescriptorProto.Types.Type.Sfixed32:
            return "(int)ProtoReader.ReadFixed32(stream)";
        case FieldDescriptorProto.Types.Type.Sfixed64:
            return "(long)ProtoReader.ReadFixed64(stream)";
        case FieldDescriptorProto.Types.Type.Enum:
            return $"({NormalizeTypeName(field.TypeName)})ProtoReader.ReadVarint32(stream)";
        case FieldDescriptorProto.Types.Type.Message:
            return $"{NormalizeTypeName(field.TypeName)}.Deserialize(new MemoryStream(ProtoReader.ReadBytes(stream)))";
        default:
            throw new NotSupportedException($"Unsupported field type: {field.Type}");
    }
}
```

## Reading repeated elements

For most types, a repeated element uses the same expression as a non-repeated value:

```csharp
static string ElementReadExpr(FieldDescriptorProto field)
{
    return SingleReadExpr(field);
}
```

The important distinction is not the read expression but the surrounding repeated-field code, especially for packed scalar fields.

## Naming helpers

```csharp
static string PascalCase(string name)
{
    if (string.IsNullOrEmpty(name))
        return name;

    var parts = name.Split('_');
    for (int i = 0; i < parts.Length; i++)
    {
        if (parts[i].Length > 0)
            parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
    }

    return string.Join("", parts);
}

static string LowerFirst(string value)
{
    if (string.IsNullOrEmpty(value))
        return value;

    return char.ToLowerInvariant(value[0]) + value.Substring(1);
}
```

## Default values

Generator-side helper:

```csharp
static string DefaultValueExpressionForType(FieldDescriptorProto field)
{
    switch (field.Type)
    {
        case FieldDescriptorProto.Types.Type.Double: return "0D";
        case FieldDescriptorProto.Types.Type.Float: return "0F";
        case FieldDescriptorProto.Types.Type.Int32:
        case FieldDescriptorProto.Types.Type.Sint32:
        case FieldDescriptorProto.Types.Type.Sfixed32:
            return "0";
        case FieldDescriptorProto.Types.Type.Int64:
        case FieldDescriptorProto.Types.Type.Sint64:
        case FieldDescriptorProto.Types.Type.Sfixed64:
            return "0L";
        case FieldDescriptorProto.Types.Type.Uint32:
        case FieldDescriptorProto.Types.Type.Fixed32:
            return "0U";
        case FieldDescriptorProto.Types.Type.Uint64:
        case FieldDescriptorProto.Types.Type.Fixed64:
            return "0UL";
        case FieldDescriptorProto.Types.Type.Bool:
            return "false";
        case FieldDescriptorProto.Types.Type.String:
            return "\"\"";
        case FieldDescriptorProto.Types.Type.Bytes:
        case FieldDescriptorProto.Types.Type.Message:
            return "null";
        case FieldDescriptorProto.Types.Type.Enum:
            return $"({NormalizeTypeName(field.TypeName)})0";
        default:
            return "default";
    }
}
```
