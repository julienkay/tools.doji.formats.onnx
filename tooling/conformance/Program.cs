using System.Collections;
using System.Reflection;
using Google.Protobuf;
using Google.Protobuf.Reflection;

// Build-time-only independent oracle. No official parser ships in the package.
// Persist the official messages as a corpus that Unity also parses through Burst.
var repository = new DirectoryInfo(AppContext.BaseDirectory);
while (!File.Exists(Path.Combine(repository.FullName, "VISION.md")))
    repository = repository.Parent ?? throw new DirectoryNotFoundException("Cannot locate repository root.");
string output = Path.GetFullPath(args.Length == 0 ? Path.Combine(repository.FullName, "projects/Onnx/Logs/Conformance") : args[0]);
Directory.CreateDirectory(output);
var random = new Random(6719);
int compared = 0;
for (int sample = 0; sample < 128; sample++) {
    var message = new Onnx.ModelProto();
    Populate(message, 0);
    byte[] bytes = message.ToByteArray();
    using var stream = new MemoryStream(bytes);
    Compare(message, Doji.ONNX.ModelProto.Deserialize(stream), "model");
    Compare(message, Doji.ONNX.ModelProto.Deserialize(bytes.AsSpan()), "span model");
    File.WriteAllBytes(Path.Combine(output, $"official-{sample:D3}.onnx"), bytes);
    compared++;
}
Console.WriteLine($"Official Google.Protobuf parity passed: {compared} deterministic models. Corpus: {output}");

void Populate(IMessage message, int depth) {
    foreach (var field in message.Descriptor.Fields.InDeclarationOrder()) {
        if (field.ContainingOneof != null && random.Next(2) == 0) continue;
        if (field.FieldType == FieldType.Message && depth >= 4) continue;
        int count = field.IsRepeated ? random.Next(1, 5) : 1;
        for (int n = 0; n < count; n++) {
            object value;
            switch (field.FieldType) {
                case FieldType.Message:
                    var child = (IMessage)Activator.CreateInstance(field.MessageType.ClrType)!;
                    Populate(child, depth + 1); value = child; break;
                case FieldType.String: value = "value-✓-" + random.Next(10000); break;
                case FieldType.Bytes:
                    byte[] buffer = new byte[random.Next(0, 200)]; random.NextBytes(buffer);
                    value = ByteString.CopyFrom(buffer); break;
                case FieldType.Enum: value = Enum.ToObject(field.EnumType.ClrType, random.Next(-2, 30)); break;
                case FieldType.Int32: value = random.Next(-10000, 10000); break;
                case FieldType.Int64: value = random.NextInt64(long.MinValue, long.MaxValue); break;
                case FieldType.UInt64: value = unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue)); break;
                case FieldType.Float: value = (float)(random.NextDouble() * 200 - 100); break;
                case FieldType.Double: value = random.NextDouble() * 200 - 100; break;
                default: throw new NotSupportedException(field.FieldType.ToString());
            }
            if (field.IsRepeated) ((IList)field.Accessor.GetValue(message)).Add(value);
            else field.Accessor.SetValue(message, value);
        }
    }
}

void Compare(IMessage official, object managed, string path) {
    foreach (var field in official.Descriptor.Fields.InDeclarationOrder()) {
        var property = managed.GetType().GetProperty(field.PropertyName, BindingFlags.Instance | BindingFlags.Public)
            ?? throw new Exception("Missing property: " + path + "." + field.PropertyName);
        object? expected = field.Accessor.GetValue(official);
        object? actual = property.GetValue(managed);
        if (field.IsRepeated) {
            var a = ((IEnumerable)expected).Cast<object>().ToArray();
            var b = ((IEnumerable)actual!).Cast<object>().ToArray();
            if (a.Length != b.Length) throw new Exception("Count mismatch: " + path + "." + field.Name);
            for (int i = 0; i < a.Length; i++) CompareValue(a[i], b[i], path + "." + field.Name + "[" + i + "]");
        } else CompareValue(expected, actual, path + "." + field.Name);
    }
}

void CompareValue(object? expected, object? actual, string path) {
    if (expected is IMessage child) { Compare(child, actual ?? throw new Exception("Missing message: " + path), path); return; }
    if (expected is ByteString bytes) {
        if (!bytes.Span.SequenceEqual((byte[]?)actual ?? Array.Empty<byte>())) throw new Exception("Bytes mismatch: " + path);
        return;
    }
    if (expected is string text) actual ??= "";
    if (expected is Enum) expected = Convert.ToInt32(expected);
    if (actual is Enum) actual = Convert.ToInt32(actual);
    if (!Equals(expected, actual)) throw new Exception($"Mismatch at {path}: {expected} vs {actual}");
}
