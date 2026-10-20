using System;
using System.IO;
using NUnit.Framework;

namespace Doji.ONNX.Editor.Tests
{
    /// <summary>Wire-format tests for the generated deserializers in <c>Onnx.cs</c>.</summary>
    public class GeneratedParserTests
    {
        static T Parse<T>(ProtoWriter writer, Func<Stream, T> deserialize)
        {
            using var stream = new MemoryStream(writer.ToArray());
            return deserialize(stream);
        }

        // ---- Enums ----

        [Test]
        public void AttributeType_UsesSchemaValues()
        {
            Assert.That((int)AttributeProto.Types.AttributeType.Undefined, Is.EqualTo(0));
            Assert.That((int)AttributeProto.Types.AttributeType.Graph, Is.EqualTo(5));
            Assert.That((int)AttributeProto.Types.AttributeType.Floats, Is.EqualTo(6));
            Assert.That((int)AttributeProto.Types.AttributeType.Ints, Is.EqualTo(7));
            Assert.That((int)AttributeProto.Types.AttributeType.Strings, Is.EqualTo(8));
            Assert.That((int)AttributeProto.Types.AttributeType.Tensors, Is.EqualTo(9));
            Assert.That((int)AttributeProto.Types.AttributeType.Graphs, Is.EqualTo(10));
            Assert.That((int)AttributeProto.Types.AttributeType.SparseTensor, Is.EqualTo(11));
            Assert.That((int)AttributeProto.Types.AttributeType.SparseTensors, Is.EqualTo(12));
            Assert.That((int)AttributeProto.Types.AttributeType.TypeProto, Is.EqualTo(13));
            Assert.That((int)AttributeProto.Types.AttributeType.TypeProtos, Is.EqualTo(14));
        }

        [Test]
        public void AttributeType_ParsedFromWire_MatchesSchemaName()
        {
            var attribute = Parse(new ProtoWriter()
                    .String(1, "axes")
                    .Int32(20, 7)
                    .Int64(8, 0)
                    .Int64(8, -1),
                AttributeProto.Deserialize);

            Assert.That(attribute.Type, Is.EqualTo(AttributeProto.Types.AttributeType.Ints));
            Assert.That(attribute.Ints, Is.EqualTo(new long[] { 0, -1 }));
        }

        [Test]
        public void DataType_UsesSchemaValues()
        {
            Assert.That((int)TensorProto.Types.DataType.Float, Is.EqualTo(1));
            Assert.That((int)TensorProto.Types.DataType.Int8, Is.EqualTo(3));
            Assert.That((int)TensorProto.Types.DataType.Int64, Is.EqualTo(7));
            Assert.That((int)TensorProto.Types.DataType.Bfloat16, Is.EqualTo(16));
            Assert.That((int)TensorProto.Types.DataType.Float8e8m0, Is.EqualTo(24));
            Assert.That((int)TensorProto.Types.DataLocation.External, Is.EqualTo(1));
        }

        [Test]
        public void TopLevelEnums_AreGenerated()
        {
            Assert.That((int)Version.StartVersion, Is.EqualTo(0));
            Assert.That((int)Version.IrVersion20171010, Is.EqualTo(1));
            Assert.That((int)Version.IrVersion20250512, Is.EqualTo(11));
            Assert.That((int)Version.IrVersion, Is.EqualTo(12));
            Assert.That((int)OperatorStatus.Experimental, Is.EqualTo(0));
            Assert.That((int)OperatorStatus.Stable, Is.EqualTo(1));
        }

        [Test]
        public void UnknownEnumValue_IsPreservedAsNumber()
        {
            var attribute = Parse(new ProtoWriter().Int32(20, 99), AttributeProto.Deserialize);

            Assert.That((int)attribute.Type, Is.EqualTo(99));
        }

        // ---- Negative int32 ----

        [Test]
        public void Int32Data_NegativeUnpackedValues_Parse()
        {
            var tensor = Parse(new ProtoWriter()
                    .Int32(5, -1)
                    .Int32(5, -128)
                    .Int32(5, 127),
                TensorProto.Deserialize);

            Assert.That(tensor.Int32Data, Is.EqualTo(new[] { -1, -128, 127 }));
        }

        [Test]
        public void Int32Data_NegativePackedValues_Parse()
        {
            var packed = new ProtoWriter().RawInt32(-1).RawInt32(int.MinValue).RawInt32(3);
            var tensor = Parse(new ProtoWriter().Message(5, packed), TensorProto.Deserialize);

            Assert.That(tensor.Int32Data, Is.EqualTo(new[] { -1, int.MinValue, 3 }));
        }

        [Test]
        public void Int32Field_NegativeValue_Parses()
        {
            var config = Parse(new ProtoWriter().Int32(3, -2), NodeDeviceConfigurationProto.Deserialize);

            Assert.That(config.PipelineStage, Is.EqualTo(-2));
        }

        // ---- Repeated scalars ----

        [Test]
        public void RepeatedInt64_PackedAndUnpacked_BothParse()
        {
            var packed = new ProtoWriter().RawVarint(2).RawVarint(3);
            var tensor = Parse(new ProtoWriter()
                    .Int64(1, 1)
                    .Message(1, packed)
                    .Int64(1, -4),
                TensorProto.Deserialize);

            Assert.That(tensor.Dims, Is.EqualTo(new long[] { 1, 2, 3, -4 }));
        }

        [Test]
        public void RepeatedFloat_PackedAndUnpacked_BothParse()
        {
            var packed = new ProtoWriter().RawFloat(2.5f).RawFloat(-3f);
            var tensor = Parse(new ProtoWriter()
                    .Float(4, 1f)
                    .Message(4, packed),
                TensorProto.Deserialize);

            Assert.That(tensor.FloatData, Is.EqualTo(new[] { 1f, 2.5f, -3f }));
        }

        [Test]
        public void RepeatedDoubleAndUint64_PackedAndUnpacked_BothParse()
        {
            var tensor = Parse(new ProtoWriter()
                    .Double(10, 1.5)
                    .Message(10, new ProtoWriter().RawDouble(-2.5))
                    .Varint(11, ulong.MaxValue)
                    .Message(11, new ProtoWriter().RawVarint(7)),
                TensorProto.Deserialize);

            Assert.That(tensor.DoubleData, Is.EqualTo(new[] { 1.5, -2.5 }));
            Assert.That(tensor.Uint64Data, Is.EqualTo(new[] { ulong.MaxValue, 7ul }));
        }

        [Test]
        public void PackedPayload_EndingInsideValue_Throws()
        {
            // A packed float payload of 6 bytes holds one and a half floats.
            var tensor = new ProtoWriter().Message(4, new ProtoWriter().RawBytes(new byte[6]));

            Assert.Throws<InvalidDataException>(() => Parse(tensor, TensorProto.Deserialize));
        }

        [Test]
        public void RepeatedStringsAndBytes_Parse()
        {
            var node = Parse(new ProtoWriter()
                    .String(1, "a")
                    .String(1, "b")
                    .String(2, "y"),
                NodeProto.Deserialize);

            Assert.That(node.Input, Is.EqualTo(new[] { "a", "b" }));
            Assert.That(node.Output, Is.EqualTo(new[] { "y" }));
        }

        // ---- Unknown fields and wire-type mismatches ----

        [Test]
        public void UnknownFields_OfEveryWireType_AreSkipped()
        {
            var model = Parse(new ProtoWriter()
                    .Int64(1, 9)
                    .Varint(99, 300)
                    .Fixed64(98, 1)
                    .String(97, "future field")
                    .Fixed32(96, 1)
                    .String(2, "producer"),
                ModelProto.Deserialize);

            Assert.That(model.IrVersion, Is.EqualTo(9));
            Assert.That(model.ProducerName, Is.EqualTo("producer"));
        }

        [Test]
        public void KnownField_WithUnexpectedWireType_IsSkipped()
        {
            // ModelProto.producer_name (field 2) is a string, so a varint on field 2 is not it.
            var model = Parse(new ProtoWriter()
                    .Varint(2, 5)
                    .Fixed32(7, 1)
                    .String(3, "1.0"),
                ModelProto.Deserialize);

            Assert.That(model.ProducerName, Is.Null);
            Assert.That(model.Graph, Is.Null);
            Assert.That(model.ProducerVersion, Is.EqualTo("1.0"));
        }

        [Test]
        public void GroupWireType_Throws()
        {
            var model = new ProtoWriter().Tag(50, 3);

            Assert.Throws<InvalidDataException>(() => Parse(model, ModelProto.Deserialize));
        }

        // ---- Nested messages ----

        [Test]
        public void NestedMessages_ParseThroughAllLevels()
        {
            var tensor = new ProtoWriter().String(8, "w").Int32(2, (int)TensorProto.Types.DataType.Float);
            var attribute = new ProtoWriter().String(1, "value").Int32(20, 4).Message(5, tensor);
            var node = new ProtoWriter().String(4, "Constant").Message(5, attribute);
            var dim = new ProtoWriter().String(2, "batch");
            var shape = new ProtoWriter().Message(1, dim);
            var tensorType = new ProtoWriter().Int32(1, 1).Message(2, shape);
            var type = new ProtoWriter().Message(1, tensorType);
            var input = new ProtoWriter().String(1, "x").Message(2, type);
            var graph = new ProtoWriter().Message(1, node).String(2, "main").Message(11, input);
            var opset = new ProtoWriter().String(1, "").Int64(2, 17);
            var model = Parse(new ProtoWriter()
                    .Int64(1, 8)
                    .Message(8, opset)
                    .Message(7, graph),
                ModelProto.Deserialize);

            Assert.That(model.IrVersion, Is.EqualTo(8));
            Assert.That(model.OpsetImport[0].Version, Is.EqualTo(17));
            Assert.That(model.Graph.Name, Is.EqualTo("main"));
            Assert.That(model.Graph.Node[0].OpType, Is.EqualTo("Constant"));
            var parsedAttribute = model.Graph.Node[0].Attribute[0];
            Assert.That(parsedAttribute.Type, Is.EqualTo(AttributeProto.Types.AttributeType.Tensor));
            Assert.That(parsedAttribute.T.Name, Is.EqualTo("w"));
            Assert.That(parsedAttribute.T.DataType, Is.EqualTo((int)TensorProto.Types.DataType.Float));
            var parsedType = model.Graph.Input[0].Type;
            Assert.That(parsedType.ValueCase, Is.EqualTo(TypeProto.ValueOneofCase.TensorType));
            Assert.That(parsedType.TensorType.ElemType, Is.EqualTo(1));
            Assert.That(parsedType.TensorType.Shape.Dim[0].DimParam, Is.EqualTo("batch"));
        }

        [Test]
        public void SingularMessage_AppearingTwice_IsMerged()
        {
            // Protobuf merges repeated occurrences of a non-repeated message field.
            var model = Parse(new ProtoWriter()
                    .Message(7, new ProtoWriter().String(2, "first").String(10, "doc"))
                    .Message(7, new ProtoWriter().String(2, "second").Message(1, new ProtoWriter().String(4, "Relu"))),
                ModelProto.Deserialize);

            Assert.That(model.Graph.Name, Is.EqualTo("second"));
            Assert.That(model.Graph.DocString, Is.EqualTo("doc"));
            Assert.That(model.Graph.Node, Has.Count.EqualTo(1));
        }

        [Test]
        public void NestedMessage_LongerThanParent_Throws()
        {
            // The graph field declares 100 bytes but the model has only 3.
            var model = new ProtoWriter().Tag(7, 2).RawVarint(100).RawBytes(new byte[] { 0x12, 0x01, 0x41 });

            Assert.Throws<InvalidDataException>(() => Parse(model, ModelProto.Deserialize));
        }

        [Test]
        public void NestedField_CrossingMessageEnd_Throws()
        {
            // Inside a 3-byte graph, graph.name declares 5 bytes. The bytes exist in the
            // stream (they belong to the next model field), but not inside the graph.
            var model = new ProtoWriter()
                .Tag(7, 2).RawVarint(3).RawBytes(new byte[] { 0x12, 0x05, 0x41 })
                .String(2, "producer");

            Assert.Throws<InvalidDataException>(() => Parse(model, ModelProto.Deserialize));
        }

        [Test]
        public void TruncatedTopLevelField_Throws()
        {
            var model = new ProtoWriter().Tag(2, 2).RawVarint(10).RawBytes(new byte[] { 0x41 });

            Assert.Throws<InvalidDataException>(() => Parse(model, ModelProto.Deserialize));
        }

        [Test]
        public void MergeFrom_ReadsOnlyUntilEnd()
        {
            var bytes = new ProtoWriter()
                .String(1, "key")
                .String(2, "value")
                .String(1, "after the message")
                .ToArray();
            int messageLength = new ProtoWriter().String(1, "key").String(2, "value").ToArray().Length;
            using var stream = new MemoryStream(bytes);

            var entry = new StringStringEntryProto();
            entry.MergeFrom(stream, messageLength);

            Assert.That(entry.Key, Is.EqualTo("key"));
            Assert.That(entry.Value, Is.EqualTo("value"));
            Assert.That(stream.Position, Is.EqualTo(messageLength));
        }

        // ---- Oneof ----

        [Test]
        public void Oneof_LastCaseWins()
        {
            var dimension = Parse(new ProtoWriter()
                    .Int64(1, 3)
                    .String(2, "batch"),
                TensorShapeProto.Types.Dimension.Deserialize);

            Assert.That(dimension.ValueCase, Is.EqualTo(TensorShapeProto.Types.Dimension.ValueOneofCase.DimParam));
            Assert.That(dimension.DimParam, Is.EqualTo("batch"));
            Assert.That(dimension.DimValue, Is.EqualTo(0));
        }

        [Test]
        public void Oneof_NoCaseSet_ReturnsDefaults()
        {
            var dimension = Parse(new ProtoWriter(), TensorShapeProto.Types.Dimension.Deserialize);

            Assert.That(dimension.ValueCase, Is.EqualTo(TensorShapeProto.Types.Dimension.ValueOneofCase.None));
            Assert.That(dimension.DimParam, Is.EqualTo(""));
            Assert.That(dimension.DimValue, Is.EqualTo(0));
        }

        // ---- Streams ----

        [Test]
        public void Deserialize_WithShortReads_Parses()
        {
            var bytes = new ProtoWriter()
                .String(2, "producer")
                .Message(7, new ProtoWriter().String(2, "main"))
                .ToArray();

            var model = ModelProto.Deserialize(new TrickleStream(bytes));

            Assert.That(model.ProducerName, Is.EqualTo("producer"));
            Assert.That(model.Graph.Name, Is.EqualTo("main"));
        }

        [Test]
        public void Deserialize_NonSeekableStream_Parses()
        {
            var bytes = new ProtoWriter()
                .String(2, "producer")
                .Message(7, new ProtoWriter().String(2, "main"))
                .ToArray();

            var model = ModelProto.Deserialize(new TrickleStream(bytes, canSeek: false));

            Assert.That(model.ProducerName, Is.EqualTo("producer"));
            Assert.That(model.Graph.Name, Is.EqualTo("main"));
        }

        [Test]
        public void Deserialize_StartsAtCurrentPosition()
        {
            var bytes = new ProtoWriter().RawBytes(new byte[] { 0xFF, 0xFF }).String(2, "producer").ToArray();
            using var stream = new MemoryStream(bytes) { Position = 2 };

            Assert.That(ModelProto.Deserialize(stream).ProducerName, Is.EqualTo("producer"));
        }

        [Test]
        public void Deserialize_NullStream_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => ModelProto.Deserialize(null));
        }

        // ---- Generated type shape ----

        [Test]
        public void GeneratedMessageTypes_AreSealed()
        {
            foreach (var type in typeof(ModelProto).Assembly.GetTypes())
            {
                bool isMessage = type.IsClass && !type.IsAbstract && type.Namespace == "Doji.ONNX" &&
                                 type.GetMethod("Deserialize", new[] { typeof(Stream) }) != null;
                if (isMessage)
                    Assert.That(type.IsSealed, Is.True, type.FullName);
            }
        }
    }
}
