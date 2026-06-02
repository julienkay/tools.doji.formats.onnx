# Nested Messages and Nested Enums

ONNX uses nested protobuf messages, for example:

```protobuf
message TypeProto {
  message Tensor {
    int32 elem_type = 1;
  }

  Tensor tensor_type = 1;
}
```

## Descriptor representation

Nested declarations appear in:

```csharp
DescriptorProto.NestedType
DescriptorProto.EnumType
```

The generator must recursively emit nested messages and nested enums.

## Generated C# shape

Use a `Types` container, matching the shape of the official C# generator:

```csharp
public sealed partial class TypeProto
{
    public Types.Tensor TensorType { get; set; }

    public static partial class Types
    {
        public sealed partial class Tensor
        {
            public int ElemType { get; set; }

            public static Tensor Deserialize(Stream stream)
            {
                ...
            }
        }
    }

    public static TypeProto Deserialize(Stream stream)
    {
        ...
    }
}
```

## Recursive message generation

Generator-side sketch:

```csharp
static void GenerateMessage(
    StringBuilder writer,
    DescriptorProto msg,
    string indent)
{
    writer.AppendLine($"{indent}public sealed partial class {PascalCase(msg.Name)}");
    writer.AppendLine($"{indent}{{");

    EmitProperties(writer, msg, indent + "    ");
    EmitOneofs(writer, msg, indent + "    ");
    EmitDeserialize(writer, msg, indent + "    ");

    if (msg.EnumType.Count > 0 || msg.NestedType.Count > 0)
    {
        writer.AppendLine($"{indent}    public static partial class Types");
        writer.AppendLine($"{indent}    {{");

        foreach (var nestedEnum in msg.EnumType)
            GenerateEnum(writer, nestedEnum, indent + "        ");

        foreach (var nestedMessage in msg.NestedType)
            GenerateMessage(writer, nestedMessage, indent + "        ");

        writer.AppendLine($"{indent}    }}");
    }

    writer.AppendLine($"{indent}}}");
}
```

## Type name normalization

Protobuf type names often look like this:

```text
.onnx.TypeProto.Tensor
```

The generated C# reference should be:

```text
onnx.TypeProto.Types.Tensor
```

A simple ONNX-specific normalizer:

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

## Caveat

The simple normalizer assumes:

- one-part package name, such as `onnx`
- top-level message followed by nested messages

For a general-purpose generator, maintain a descriptor symbol table and resolve each `.proto` symbol exactly.
