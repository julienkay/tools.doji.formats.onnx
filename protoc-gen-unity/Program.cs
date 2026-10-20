using Google.Protobuf;
using Google.Protobuf.Compiler;
using Google.Protobuf.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Text;
using FieldType = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Type;
using FieldLabel = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Label;

namespace Doji.UnityProtoGen {

    /// <summary>
    /// protoc plugin that turns proto3 schemas into dependency-free C# deserializers.
    /// The generated code calls only <c>ProtoReader</c> from the Unity package.
    /// </summary>
    public static class ProtoCompiler {

        static int Main() {
            var request = CodeGeneratorRequest.Parser.ParseFrom(Console.OpenStandardInput());
            var response = new CodeGeneratorResponse();

            try {
                var options = GeneratorOptions.Parse(request.Parameter);
                var typeNames = new TypeNameMap(request.ProtoFile);
                foreach (var file in request.ProtoFile.Where(f => request.FileToGenerate.Contains(f.Name))) {
                    response.File.Add(new CodeGeneratorResponse.Types.File {
                        Name = PascalCase(Path.GetFileNameWithoutExtension(file.Name)) + ".cs",
                        Content = new FileGenerator(file, typeNames, options).Generate()
                    });
                }
            } catch (NotSupportedException e) {
                // protoc prints this error and exits with a non-zero status.
                response.Error = e.Message;
            }

            using var output = Console.OpenStandardOutput();
            response.WriteTo(output);
            return 0;
        }

        internal static string Namespace(FileDescriptorProto file) {
            if (string.IsNullOrEmpty(file.Package))
                throw new NotSupportedException($"{file.Name}: a package declaration is required.");
            return "Doji." + file.Package.ToUpperInvariant();
        }

        internal static string PascalCase(string text) {
            var parts = text.Split('_', StringSplitOptions.RemoveEmptyEntries);
            return string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));
        }

        /// <summary>FLOAT8E4M3FN -> Float8e4m3fn, IR_VERSION_2017_10_10 -> IrVersion20171010.</summary>
        internal static string PascalCaseEnumValue(string text) {
            var parts = text.Split('_', StringSplitOptions.RemoveEmptyEntries);
            return string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1).ToLowerInvariant()));
        }

        internal static string Identifier(string name) {
            return SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;
        }
    }

    /// <summary>
    /// Plugin options, passed as <c>--unity_opt=key=value,...</c>.
    /// <c>visibility=public|internal</c> sets the access modifier of top-level types
    /// (default <c>public</c>). Nested types stay <c>public</c> inside their parent.
    /// </summary>
    sealed class GeneratorOptions {
        public string Visibility { get; private set; } = "public";

        public static GeneratorOptions Parse(string parameter) {
            var options = new GeneratorOptions();
            foreach (var pair in (parameter ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
                var parts = pair.Split('=', 2, StringSplitOptions.TrimEntries);
                string value = parts.Length == 2 ? parts[1] : "";
                switch (parts[0]) {
                    case "visibility" when value == "public" || value == "internal":
                        options.Visibility = value;
                        break;
                    case "visibility":
                        throw new NotSupportedException($"Option visibility must be 'public' or 'internal', not '{value}'.");
                    default:
                        throw new NotSupportedException($"Unknown option '{parts[0]}'.");
                }
            }
            return options;
        }
    }

    /// <summary>Maps fully qualified proto type names (".onnx.TensorProto.Segment") to C# names.</summary>
    sealed class TypeNameMap {
        readonly Dictionary<string, string> m_Names = new();

        public TypeNameMap(IEnumerable<FileDescriptorProto> files) {
            foreach (var file in files) {
                if (string.IsNullOrEmpty(file.Package))
                    continue;
                string protoScope = "." + file.Package;
                string csScope = ProtoCompiler.Namespace(file);
                foreach (var e in file.EnumType)
                    Add(protoScope + "." + e.Name, csScope + "." + e.Name);
                foreach (var m in file.MessageType)
                    AddMessage(m, protoScope, csScope);
            }
        }

        void AddMessage(DescriptorProto message, string protoScope, string csScope) {
            string protoName = protoScope + "." + message.Name;
            string csName = csScope + "." + message.Name;
            Add(protoName, csName);
            foreach (var e in message.EnumType)
                Add(protoName + "." + e.Name, csName + ".Types." + e.Name);
            foreach (var nested in message.NestedType)
                AddMessage(nested, protoName, csName + ".Types");
        }

        void Add(string protoName, string csName) {
            m_Names.Add(protoName, "global::" + csName);
        }

        public string this[string protoName] {
            get {
                if (!m_Names.TryGetValue(protoName, out var name))
                    throw new NotSupportedException($"Unknown type '{protoName}'.");
                return name;
            }
        }
    }

    sealed class FileGenerator {
        readonly FileDescriptorProto m_File;
        readonly TypeNameMap m_TypeNames;
        readonly GeneratorOptions m_Options;
        readonly StringBuilder m_Writer = new();

        public FileGenerator(FileDescriptorProto file, TypeNameMap typeNames, GeneratorOptions options) {
            if (file.Syntax != "proto3")
                throw new NotSupportedException($"{file.Name}: only proto3 schemas are supported.");
            m_File = file;
            m_TypeNames = typeNames;
            m_Options = options;
        }

        public string Generate() {
            Line("// <auto-generated>");
            Line("//     Generated by protoc-gen-unity from " + m_File.Name + ".");
            Line("//     Change the generator, not this file: edits are lost on regeneration.");
            Line("// </auto-generated>");
            Line("using System.Collections.Generic;");
            Line("using System.IO;");
            Line();
            Line($"namespace {ProtoCompiler.Namespace(m_File)} {{");

            foreach (var e in m_File.EnumType)
                GenerateEnum(e, m_Options.Visibility);
            foreach (var message in m_File.MessageType)
                GenerateMessage(message, m_Options.Visibility);

            Line("}");

            return CSharpSyntaxTree.ParseText(m_Writer.ToString())
                .GetRoot()
                .NormalizeWhitespace(eol: "\n")
                .ToFullString();
        }

        // Always '\n', so the output does not depend on the OS that runs protoc.
        void Line(string text = "") => m_Writer.Append(text).Append('\n');

        void GenerateEnum(EnumDescriptorProto e, string visibility = "public") {
            var names = new HashSet<string>();
            Line($"{visibility} enum {e.Name} {{");
            foreach (var value in e.Value) {
                string name = ProtoCompiler.PascalCaseEnumValue(value.Name);
                if (!names.Add(name))
                    throw new NotSupportedException($"Enum {e.Name}: values map to the same C# name '{name}'.");
                Line($"{name} = {value.Number},");
            }
            Line("}");
        }

        void GenerateMessage(DescriptorProto message, string visibility = "public") {
            if (message.Options?.MapEntry == true)
                throw new NotSupportedException($"{message.Name}: map fields are not supported.");

            Line($"{visibility} sealed partial class {message.Name} {{");

            if (message.NestedType.Count > 0 || message.EnumType.Count > 0) {
                Line("public static partial class Types {");
                foreach (var nested in message.NestedType)
                    GenerateMessage(nested);
                foreach (var e in message.EnumType)
                    GenerateEnum(e);
                Line("}");
            }

            foreach (var field in message.Field) {
                if (field.Type == FieldType.Group)
                    throw new NotSupportedException($"{message.Name}.{field.Name}: groups are not supported.");
                if (field.Proto3Optional)
                    throw new NotSupportedException($"{message.Name}.{field.Name}: proto3 optional fields are not supported.");
            }

            foreach (var field in message.Field.Where(f => !f.HasOneofIndex)) {
                string type = CSharpType(field);
                string name = PropertyName(field);
                if (IsRepeated(field))
                    Line($"public List<{type}> {name} {{ get; }} = new List<{type}>();");
                else
                    Line($"public {type} {name} {{ get; set; }}");
            }

            for (int i = 0; i < message.OneofDecl.Count; i++)
                GenerateOneof(message, i);

            GenerateDeserialize(message);
            Line("}");
        }

        void GenerateOneof(DescriptorProto message, int index) {
            string name = ProtoCompiler.PascalCase(message.OneofDecl[index].Name);
            string caseEnum = name + "OneofCase";
            string caseField = "_" + LowerFirst(name) + "Case";
            var fields = message.Field.Where(f => f.HasOneofIndex && f.OneofIndex == index).ToList();

            Line($"public enum {caseEnum} {{ None = 0, {string.Join(", ", fields.Select(f => $"{PropertyName(f)} = {f.Number}"))} }}");
            Line($"{caseEnum} {caseField} = {caseEnum}.None;");
            Line($"public {caseEnum} {name}Case => {caseField};");

            foreach (var field in fields)
                Line($"{CSharpType(field)} {BackingField(name, field)};");

            foreach (var field in fields) {
                string property = PropertyName(field);
                Line($"public {CSharpType(field)} {property} {{");
                Line($"get => {caseField} == {caseEnum}.{property} ? {BackingField(name, field)} : {DefaultValue(field)};");
                Line($"set {{ Clear{name}(); {BackingField(name, field)} = value; {caseField} = {caseEnum}.{property}; }}");
                Line("}");
            }

            Line($"public void Clear{name}() {{");
            foreach (var field in fields)
                Line($"{BackingField(name, field)} = default;");
            Line($"{caseField} = {caseEnum}.None;");
            Line("}");
        }

        void GenerateDeserialize(DescriptorProto message) {
            Line($"/// <summary>Reads a {message.Name} from the current position to the end of <paramref name=\"stream\"/>.</summary>");
            Line($"public static {message.Name} Deserialize(Stream stream) {{");
            Line("stream = ProtoReader.EnsureSeekable(stream);");
            Line($"var message = new {message.Name}();");
            Line("message.MergeFrom(stream, stream.Length);");
            Line("return message;");
            Line("}");
            Line();
            Line("/// <summary>");
            Line("/// Reads fields from the current position up to the absolute position <paramref name=\"end\"/>");
            Line("/// and merges them into this message. Needs a seekable stream.");
            Line("/// </summary>");
            Line("public void MergeFrom(Stream stream, long end) {");
            Line("while (stream.Position < end) {");
            Line("uint tag = ProtoReader.ReadTag(stream);");
            Line("int fieldNumber = (int)(tag >> 3);");
            Line("int wireType = (int)(tag & 7);");
            Line("switch (fieldNumber) {");

            foreach (var field in message.Field)
                GenerateFieldRead(message, field);

            Line("default:");
            Line("ProtoReader.SkipField(stream, wireType, end);");
            Line("break;");
            Line("}");
            Line("}");
            Line("ProtoReader.ExpectEnd(stream, end);");
            Line("}");
        }

        void GenerateFieldRead(DescriptorProto message, FieldDescriptorProto field) {
            string property = PropertyName(field);
            int wireType = WireType(field.Type);

            if (field.Type == FieldType.Message) {
                string type = CSharpType(field);
                Line($"case {field.Number} when wireType == 2: {{");
                Line("long fieldEnd = ProtoReader.ReadLengthDelimitedEnd(stream, end);");
                if (IsRepeated(field)) {
                    Line($"var item = new {type}();");
                    Line("item.MergeFrom(stream, fieldEnd);");
                    Line($"{property}.Add(item);");
                } else if (field.HasOneofIndex) {
                    string oneof = ProtoCompiler.PascalCase(message.OneofDecl[field.OneofIndex].Name);
                    Line($"if ({oneof}Case != {oneof}OneofCase.{property})");
                    Line($"{property} = new {type}();");
                    Line($"{property}.MergeFrom(stream, fieldEnd);");
                } else {
                    Line($"({property} ??= new {type}()).MergeFrom(stream, fieldEnd);");
                }
                Line("break;");
                Line("}");
                return;
            }

            string read = ReadExpression(field);

            if (!IsRepeated(field)) {
                Line($"case {field.Number} when wireType == {wireType}:");
                Line($"{property} = {read};");
                Line("break;");
                return;
            }

            if (wireType != 2) {
                // Packed form: one length-delimited run of values.
                Line($"case {field.Number} when wireType == 2: {{");
                Line("long packedEnd = ProtoReader.ReadLengthDelimitedEnd(stream, end);");
                int size = FixedSize(field.Type);
                if (size > 0) {
                    Line($"int count = ProtoReader.PackedFixedCount(stream, packedEnd, {size});");
                    Line($"if ({property}.Capacity < {property}.Count + count)");
                    Line($"{property}.Capacity = {property}.Count + count;");
                    Line("for (int i = 0; i < count; i++)");
                    Line($"{property}.Add({read});");
                } else {
                    Line("while (stream.Position < packedEnd)");
                    Line($"{property}.Add({read});");
                    Line("ProtoReader.ExpectEnd(stream, packedEnd);");
                }
                Line("break;");
                Line("}");
            }

            // Unpacked form: one tagged value per element.
            Line($"case {field.Number} when wireType == {wireType}:");
            Line($"{property}.Add({read});");
            Line("break;");
        }

        string ReadExpression(FieldDescriptorProto field) {
            switch (field.Type) {
                case FieldType.Int32: return "ProtoReader.ReadInt32(stream)";
                case FieldType.Int64: return "ProtoReader.ReadInt64(stream)";
                case FieldType.Uint32: return "ProtoReader.ReadVarint32(stream)";
                case FieldType.Uint64: return "ProtoReader.ReadVarint64(stream)";
                case FieldType.Sint32: return "ProtoReader.DecodeZigZag32(ProtoReader.ReadVarint32(stream))";
                case FieldType.Sint64: return "ProtoReader.DecodeZigZag64(ProtoReader.ReadVarint64(stream))";
                case FieldType.Bool: return "ProtoReader.ReadBool(stream)";
                case FieldType.Enum: return $"({CSharpType(field)})ProtoReader.ReadInt32(stream)";
                case FieldType.Fixed32: return "ProtoReader.ReadFixed32(stream)";
                case FieldType.Sfixed32: return "(int)ProtoReader.ReadFixed32(stream)";
                case FieldType.Fixed64: return "ProtoReader.ReadFixed64(stream)";
                case FieldType.Sfixed64: return "(long)ProtoReader.ReadFixed64(stream)";
                case FieldType.Float: return "ProtoReader.ReadFloat(stream)";
                case FieldType.Double: return "ProtoReader.ReadDouble(stream)";
                case FieldType.String: return "ProtoReader.ReadString(stream, end)";
                case FieldType.Bytes: return "ProtoReader.ReadBytes(stream, end)";
                default: throw new NotSupportedException($"Field '{field.Name}' has unsupported type {field.Type}.");
            }
        }

        static int WireType(FieldType type) {
            switch (type) {
                case FieldType.Double:
                case FieldType.Fixed64:
                case FieldType.Sfixed64:
                    return 1;
                case FieldType.Float:
                case FieldType.Fixed32:
                case FieldType.Sfixed32:
                    return 5;
                case FieldType.String:
                case FieldType.Bytes:
                case FieldType.Message:
                    return 2;
                default:
                    return 0;
            }
        }

        static int FixedSize(FieldType type) {
            switch (WireType(type)) {
                case 1: return 8;
                case 5: return 4;
                default: return 0;
            }
        }

        string CSharpType(FieldDescriptorProto field) {
            switch (field.Type) {
                case FieldType.Double: return "double";
                case FieldType.Float: return "float";
                case FieldType.Int32:
                case FieldType.Sint32:
                case FieldType.Sfixed32:
                    return "int";
                case FieldType.Int64:
                case FieldType.Sint64:
                case FieldType.Sfixed64:
                    return "long";
                case FieldType.Uint32:
                case FieldType.Fixed32:
                    return "uint";
                case FieldType.Uint64:
                case FieldType.Fixed64:
                    return "ulong";
                case FieldType.Bool: return "bool";
                case FieldType.String: return "string";
                case FieldType.Bytes: return "byte[]";
                case FieldType.Enum:
                case FieldType.Message:
                    return m_TypeNames[field.TypeName];
                default:
                    throw new NotSupportedException($"Field '{field.Name}' has unsupported type {field.Type}.");
            }
        }

        string DefaultValue(FieldDescriptorProto field) {
            switch (field.Type) {
                case FieldType.String: return "\"\"";
                case FieldType.Bytes:
                case FieldType.Message:
                    return "null";
                default:
                    return $"default({CSharpType(field)})";
            }
        }

        static bool IsRepeated(FieldDescriptorProto field) => field.Label == FieldLabel.Repeated;

        static string PropertyName(FieldDescriptorProto field) => ProtoCompiler.Identifier(ProtoCompiler.PascalCase(field.Name));

        static string BackingField(string oneofName, FieldDescriptorProto field) {
            return "_" + LowerFirst(oneofName) + ProtoCompiler.PascalCase(field.Name);
        }

        static string LowerFirst(string text) => char.ToLowerInvariant(text[0]) + text.Substring(1);
    }
}
