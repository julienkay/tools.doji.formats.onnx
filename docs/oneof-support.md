# Oneof Support

ONNX uses `oneof` fields. The generated code should follow the same conceptual pattern as the official C# protoc generator:

- enum indicating active oneof case
- private active-case field
- private backing fields
- public typed properties
- clear method
- deserialization assigns through the typed property

## Example proto

```protobuf
message Example {
  oneof payload {
    int32 i = 1;
    string s = 2;
    Nested m = 3;
  }
}
```

## Desired generated shape

```csharp
public sealed partial class Example
{
    public enum PayloadOneofCase
    {
        None = 0,
        I = 1,
        S = 2,
        M = 3
    }

    private PayloadOneofCase _payloadCase = PayloadOneofCase.None;
    public PayloadOneofCase PayloadCase => _payloadCase;

    private int _payloadI;
    private string _payloadS;
    private Nested _payloadM;

    public int I
    {
        get => _payloadCase == PayloadOneofCase.I ? _payloadI : 0;
        set
        {
            ClearPayload();
            _payloadI = value;
            _payloadCase = PayloadOneofCase.I;
        }
    }

    public string S
    {
        get => _payloadCase == PayloadOneofCase.S ? _payloadS : "";
        set
        {
            ClearPayload();
            _payloadS = value;
            _payloadCase = PayloadOneofCase.S;
        }
    }

    public Nested M
    {
        get => _payloadCase == PayloadOneofCase.M ? _payloadM : null;
        set
        {
            ClearPayload();
            _payloadM = value;
            _payloadCase = PayloadOneofCase.M;
        }
    }

    public void ClearPayload()
    {
        switch (_payloadCase)
        {
            case PayloadOneofCase.S:
                _payloadS = null;
                break;

            case PayloadOneofCase.M:
                _payloadM = null;
                break;

            default:
                break;
        }

        _payloadCase = PayloadOneofCase.None;
    }
}
```

## GenerateOneofEnumMembers

Generator-side helper:

```csharp
static string GenerateOneofEnumMembers(
    OneofDescriptorProto oneof,
    DescriptorProto msg,
    int oneofIndex)
{
    var fields = msg.Field
        .Where(f => f.OneofIndex == oneofIndex)
        .ToList();

    var members = new List<string>();

    foreach (var field in fields)
    {
        string name = PascalCase(field.Name);
        members.Add($"{name} = {field.Number}");
    }

    return string.Join(", ", members);
}
```

Notes:

- The `oneof` parameter is currently not needed by the implementation, but keeping it in the signature makes call sites self-documenting.
- Enum numeric values are set to proto field numbers. This is convenient for debugging and wire-format correlation.
- Official C# protoc output may use a slightly different numbering strategy; matching field numbers is acceptable as long as generated code is internally consistent.

## GetFieldsInOneof

Generator-side helper:

```csharp
static List<FieldDescriptorProto> GetFieldsInOneof(
    DescriptorProto msg,
    int oneofIndex)
{
    return msg.Field
        .Where(f => f.HasOneofIndex && f.OneofIndex == oneofIndex)
        .ToList();
}
```

Depending on the `Google.Protobuf` C# version, `HasOneofIndex` may or may not be available. If not, use:

```csharp
static List<FieldDescriptorProto> GetFieldsInOneof(
    DescriptorProto msg,
    int oneofIndex)
{
    return msg.Field
        .Where(f => f.OneofIndex == oneofIndex)
        .ToList();
}
```

But be careful: in some generated descriptor APIs, unset integer fields read as `0`, which can incorrectly include fields in the first oneof. Prefer `HasOneofIndex` if available.

## Emit oneof block

Generator-side sketch:

```csharp
static void EmitOneofs(
    StringBuilder writer,
    DescriptorProto msg,
    string indent)
{
    for (int oneofIndex = 0; oneofIndex < msg.OneofDecl.Count; oneofIndex++)
    {
        var oneof = msg.OneofDecl[oneofIndex];
        var fields = GetFieldsInOneof(msg, oneofIndex);

        string oneofName = PascalCase(oneof.Name);
        string oneofFieldPrefix = LowerFirst(oneofName);
        string enumName = oneofName + "OneofCase";

        writer.AppendLine($"{indent}public enum {enumName}");
        writer.AppendLine($"{indent}{{");
        writer.AppendLine($"{indent}    None = 0,");

        foreach (var field in fields)
            writer.AppendLine($"{indent}    {PascalCase(field.Name)} = {field.Number},");

        writer.AppendLine($"{indent}}}");
        writer.AppendLine();

        writer.AppendLine($"{indent}private {enumName} _{oneofFieldPrefix}Case = {enumName}.None;");
        writer.AppendLine($"{indent}public {enumName} {oneofName}Case => _{oneofFieldPrefix}Case;");
        writer.AppendLine();

        foreach (var field in fields)
        {
            string type = MapType(field.Type, field.TypeName);
            string prop = PascalCase(field.Name);
            writer.AppendLine($"{indent}private {type} _{oneofFieldPrefix}{prop};");
        }

        writer.AppendLine();

        foreach (var field in fields)
        {
            string type = MapType(field.Type, field.TypeName);
            string prop = PascalCase(field.Name);
            string backing = $"_{oneofFieldPrefix}{prop}";
            string defaultExpr = DefaultValueExpressionForType(field);

            writer.AppendLine($"{indent}public {type} {prop}");
            writer.AppendLine($"{indent}{{");
            writer.AppendLine($"{indent}    get => _{oneofFieldPrefix}Case == {enumName}.{prop} ? {backing} : {defaultExpr};");
            writer.AppendLine($"{indent}    set");
            writer.AppendLine($"{indent}    {{");
            writer.AppendLine($"{indent}        Clear{oneofName}();");
            writer.AppendLine($"{indent}        {backing} = value;");
            writer.AppendLine($"{indent}        _{oneofFieldPrefix}Case = {enumName}.{prop};");
            writer.AppendLine($"{indent}    }}");
            writer.AppendLine($"{indent}}}");
            writer.AppendLine();
        }

        writer.AppendLine($"{indent}public void Clear{oneofName}()");
        writer.AppendLine($"{indent}{{");
        writer.AppendLine($"{indent}    switch (_{oneofFieldPrefix}Case)");
        writer.AppendLine($"{indent}    {{");

        foreach (var field in fields)
        {
            if (IsReferenceLike(field))
            {
                string prop = PascalCase(field.Name);
                string backing = $"_{oneofFieldPrefix}{prop}";
                writer.AppendLine($"{indent}        case {enumName}.{prop}:");
                writer.AppendLine($"{indent}            {backing} = null;");
                writer.AppendLine($"{indent}            break;");
            }
        }

        writer.AppendLine($"{indent}        default:");
        writer.AppendLine($"{indent}            break;");
        writer.AppendLine($"{indent}    }}");
        writer.AppendLine($"{indent}    _{oneofFieldPrefix}Case = {enumName}.None;");
        writer.AppendLine($"{indent}}}");
        writer.AppendLine();
    }
}
```

## Reference-like fields

```csharp
static bool IsReferenceLike(FieldDescriptorProto field)
{
    switch (field.Type)
    {
        case FieldDescriptorProto.Types.Type.String:
        case FieldDescriptorProto.Types.Type.Bytes:
        case FieldDescriptorProto.Types.Type.Message:
            return true;

        default:
            return false;
    }
}
```

## Deserialize wiring

When a field belongs to a oneof, the generated deserializer should assign through the public property:

```csharp
case 1:
    msg.I = (int)ProtoReader.ReadVarint32(stream);
    break;
```

This triggers the setter, which clears the previous oneof case.

Generator-side sketch:

```csharp
if (IsOneofField(field))
{
    writer.AppendLine($"{indent}case {field.Number}:");
    writer.AppendLine($"{indent}    msg.{PascalCase(field.Name)} = {SingleReadExpr(field)};");
    writer.AppendLine($"{indent}    break;");
}
```

## IsOneofField

Prefer:

```csharp
static bool IsOneofField(FieldDescriptorProto field)
{
    return field.HasOneofIndex;
}
```

If `HasOneofIndex` is not available in the descriptor API version, create a lookup while iterating over fields and oneof indices rather than relying on default integer values.

## Important behavior

If the wire payload contains multiple fields from the same oneof, the last one wins. Assigning through the property naturally implements this behavior.
