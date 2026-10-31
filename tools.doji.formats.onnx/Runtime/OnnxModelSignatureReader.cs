using System;
using System.Collections.Generic;
using System.IO;

namespace Doji.ONNX
{
    /// <summary>
    /// Reads the graph inputs, weight sizes, and operator types of an ONNX model without loading
    /// weights or node payloads.
    /// </summary>
    /// <remarks>
    /// Streams the protobuf wire format and seeks past every field it does not need, including
    /// weight data, so the cost grows with the number of tensors and nodes, not with the file size.
    /// External data files are never opened.
    /// A known field with an unexpected wire type is skipped, like an unknown field.
    /// </remarks>
    public static class OnnxModelSignatureReader
    {
        /// <summary>Reads the signature of the ONNX file at <paramref name="filePath"/>.</summary>
        public static OnnxModelSignature ReadSignature(string filePath)
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadSignature(stream);
        }

        /// <summary>Reads the signature of a serialized ONNX model.</summary>
        /// <param name="stream">A seekable stream positioned at the start of a <c>ModelProto</c>.</param>
        public static OnnxModelSignature ReadSignature(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            if (!stream.CanSeek)
                throw new ArgumentException("ONNX signature reading requires a seekable stream.", nameof(stream));

            long end = stream.Length;
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 7 && wireType == 2)
                    return ReadGraphSignature(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end));

                ProtoReader.SkipField(stream, wireType, end);
            }

            return new OnnxModelSignature();
        }

        static OnnxModelSignature ReadGraphSignature(Stream stream, long end)
        {
            var inputs = new List<OnnxModelInputSignature>();
            var initializerNames = new HashSet<string>(StringComparer.Ordinal);
            var weightBytes = new Dictionary<TensorProto.Types.DataType, long>();
            var operatorTypes = new SortedSet<string>(StringComparer.Ordinal);

            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 1 && wireType == 2)
                {
                    string opType = ReadNodeOpType(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end));
                    if (!string.IsNullOrEmpty(opType))
                        operatorTypes.Add(opType);
                }
                else if (field == 5 && wireType == 2)
                {
                    var initializer = ReadInitializer(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end));
                    if (!string.IsNullOrEmpty(initializer.Name))
                        initializerNames.Add(initializer.Name);
                    long bytes = GetByteCount(initializer.DataType, initializer.ElementCount);
                    if (bytes > 0)
                        weightBytes[initializer.DataType] = (weightBytes.TryGetValue(initializer.DataType, out long total) ? total : 0) + bytes;
                }
                else if (field == 11 && wireType == 2)
                {
                    var input = ReadValueInfo(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end));
                    if (!string.IsNullOrEmpty(input.Name))
                        inputs.Add(input);
                }
                else
                {
                    ProtoReader.SkipField(stream, wireType, end);
                }
            }

            ProtoReader.ExpectEnd(stream, end);

            // Before IR version 4, graph inputs also list the initializers.
            var runtimeInputs = inputs.FindAll(input => !initializerNames.Contains(input.Name));
            var weights = new List<OnnxWeightBytes>();
            foreach (var pair in weightBytes)
                weights.Add(new OnnxWeightBytes { DataType = pair.Key, Bytes = pair.Value });
            weights.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            var operators = new string[operatorTypes.Count];
            operatorTypes.CopyTo(operators);
            return new OnnxModelSignature
            {
                Inputs = runtimeInputs.ToArray(),
                WeightBytes = weights.ToArray(),
                OperatorTypes = operators
            };
        }

        struct InitializerInfo
        {
            public string Name;
            public TensorProto.Types.DataType DataType;
            public long ElementCount;
        }

        static InitializerInfo ReadInitializer(Stream stream, long end)
        {
            var info = new InitializerInfo();
            long elementCount = 1;
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 1 && wireType == 0)
                {
                    elementCount = MultiplyDimension(elementCount, ProtoReader.ReadInt64(stream));
                }
                else if (field == 1 && wireType == 2)
                {
                    long packedEnd = ProtoReader.ReadLengthDelimitedEnd(stream, end);
                    while (stream.Position < packedEnd)
                        elementCount = MultiplyDimension(elementCount, ProtoReader.ReadInt64(stream));
                    ProtoReader.ExpectEnd(stream, packedEnd);
                }
                else if (field == 2 && wireType == 0)
                {
                    info.DataType = (TensorProto.Types.DataType)ProtoReader.ReadInt32(stream);
                }
                else if (field == 8 && wireType == 2)
                {
                    info.Name = ProtoReader.ReadString(stream, end);
                }
                else
                {
                    ProtoReader.SkipField(stream, wireType, end);
                }
            }

            ProtoReader.ExpectEnd(stream, end);
            info.ElementCount = elementCount;
            return info;
        }

        static long MultiplyDimension(long count, long dimension)
        {
            if (dimension <= 0 || count <= 0)
                return 0;
            return count > long.MaxValue / dimension ? long.MaxValue : count * dimension;
        }

        static string ReadNodeOpType(Stream stream, long end)
        {
            string opType = null;
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 4 && wireType == 2)
                    opType = ProtoReader.ReadString(stream, end);
                else
                    ProtoReader.SkipField(stream, wireType, end);
            }

            ProtoReader.ExpectEnd(stream, end);
            return opType;
        }

        /// <summary>
        /// Returns the storage size of <paramref name="elementCount"/> elements, rounded up for
        /// 4-bit types. Zero for types without a fixed size, such as strings.
        /// </summary>
        public static long GetByteCount(TensorProto.Types.DataType dataType, long elementCount)
        {
            if (elementCount <= 0)
                return 0;

            switch (dataType)
            {
                case TensorProto.Types.DataType.Double:
                case TensorProto.Types.DataType.Int64:
                case TensorProto.Types.DataType.Uint64:
                case TensorProto.Types.DataType.Complex64:
                    return Multiply(elementCount, 8);
                case TensorProto.Types.DataType.Complex128:
                    return Multiply(elementCount, 16);
                case TensorProto.Types.DataType.Float:
                case TensorProto.Types.DataType.Int32:
                case TensorProto.Types.DataType.Uint32:
                    return Multiply(elementCount, 4);
                case TensorProto.Types.DataType.Float16:
                case TensorProto.Types.DataType.Bfloat16:
                case TensorProto.Types.DataType.Int16:
                case TensorProto.Types.DataType.Uint16:
                    return Multiply(elementCount, 2);
                case TensorProto.Types.DataType.Uint8:
                case TensorProto.Types.DataType.Int8:
                case TensorProto.Types.DataType.Bool:
                case TensorProto.Types.DataType.Float8e4m3fn:
                case TensorProto.Types.DataType.Float8e4m3fnuz:
                case TensorProto.Types.DataType.Float8e5m2:
                case TensorProto.Types.DataType.Float8e5m2fnuz:
                case TensorProto.Types.DataType.Float8e8m0:
                    return elementCount;
                case TensorProto.Types.DataType.Uint4:
                case TensorProto.Types.DataType.Int4:
                case TensorProto.Types.DataType.Float4e2m1:
                    return elementCount / 2 + elementCount % 2;
                default:
                    return 0;
            }
        }

        static long Multiply(long count, int size)
        {
            return count > long.MaxValue / size ? long.MaxValue : count * size;
        }

        static OnnxModelInputSignature ReadValueInfo(Stream stream, long end)
        {
            var input = new OnnxModelInputSignature();
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 1 && wireType == 2)
                    input.Name = ProtoReader.ReadString(stream, end);
                else if (field == 2 && wireType == 2)
                    ReadTypeProto(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end), input);
                else
                    ProtoReader.SkipField(stream, wireType, end);
            }

            ProtoReader.ExpectEnd(stream, end);
            return input;
        }

        static void ReadTypeProto(Stream stream, long end, OnnxModelInputSignature input)
        {
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 1 && wireType == 2)
                    ReadTensorType(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end), input);
                else
                    ProtoReader.SkipField(stream, wireType, end);
            }

            ProtoReader.ExpectEnd(stream, end);
        }

        static void ReadTensorType(Stream stream, long end, OnnxModelInputSignature input)
        {
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 1 && wireType == 0)
                    input.ElementType = (TensorProto.Types.DataType)ProtoReader.ReadInt32(stream);
                else if (field == 2 && wireType == 2)
                    input.Dimensions = ReadTensorShape(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end));
                else
                    ProtoReader.SkipField(stream, wireType, end);
            }

            ProtoReader.ExpectEnd(stream, end);
        }

        static OnnxModelDimension[] ReadTensorShape(Stream stream, long end)
        {
            var dimensions = new List<OnnxModelDimension>();
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 1 && wireType == 2)
                    dimensions.Add(ReadDimension(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end), dimensions.Count));
                else
                    ProtoReader.SkipField(stream, wireType, end);
            }

            ProtoReader.ExpectEnd(stream, end);
            return dimensions.ToArray();
        }

        static OnnxModelDimension ReadDimension(Stream stream, long end, int index)
        {
            var dimension = new OnnxModelDimension { Index = index };
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);

                // dim_value and dim_param form a oneof: the last one wins.
                if (field == 1 && wireType == 0)
                {
                    dimension.DimValue = ProtoReader.ReadInt64(stream);
                    dimension.DimParam = null;
                }
                else if (field == 2 && wireType == 2)
                {
                    dimension.DimParam = ProtoReader.ReadString(stream, end);
                    dimension.DimValue = null;
                }
                else
                {
                    ProtoReader.SkipField(stream, wireType, end);
                }
            }

            ProtoReader.ExpectEnd(stream, end);
            return dimension;
        }
    }

    /// <summary>
    /// The runtime inputs of an ONNX graph, as read by <see cref="OnnxModelSignatureReader"/>.
    /// </summary>
    public sealed class OnnxModelSignature
    {
        /// <summary>Graph inputs, excluding inputs that are backed by an initializer.</summary>
        public OnnxModelInputSignature[] Inputs { get; set; } = Array.Empty<OnnxModelInputSignature>();

        /// <summary>
        /// Initializer bytes per data type, largest first, computed from each initializer's
        /// <c>data_type</c> and <c>dims</c>. Includes initializers stored in external data files.
        /// <c>Constant</c> node values and subgraphs are not counted.
        /// </summary>
        public OnnxWeightBytes[] WeightBytes { get; set; } = Array.Empty<OnnxWeightBytes>();

        /// <summary>
        /// The distinct <c>op_type</c> values of the main graph's nodes, sorted. Subgraphs of
        /// <c>If</c>, <c>Loop</c>, and <c>Scan</c> are not read.
        /// </summary>
        public string[] OperatorTypes { get; set; } = Array.Empty<string>();
    }

    /// <summary>The total initializer size of one data type.</summary>
    public sealed class OnnxWeightBytes
    {
        /// <summary>The element type of the initializers.</summary>
        public TensorProto.Types.DataType DataType { get; set; }

        /// <summary>The total size in bytes.</summary>
        public long Bytes { get; set; }
    }

    /// <summary>One tensor input of an ONNX graph.</summary>
    public sealed class OnnxModelInputSignature
    {
        /// <summary>The input name from <c>ValueInfoProto.name</c>.</summary>
        public string Name { get; set; }

        /// <summary>
        /// The element type. <see cref="TensorProto.Types.DataType.Undefined"/> when the input
        /// is not a tensor or the model does not declare it.
        /// </summary>
        public TensorProto.Types.DataType ElementType { get; set; }

        /// <summary>The input shape, in declaration order. Empty when the model declares no shape.</summary>
        public OnnxModelDimension[] Dimensions { get; set; } = Array.Empty<OnnxModelDimension>();
    }

    /// <summary>One dimension of an ONNX input shape.</summary>
    public sealed class OnnxModelDimension
    {
        /// <summary>Zero-based position of the dimension in the shape.</summary>
        public int Index { get; set; }

        /// <summary>The fixed size, or <c>null</c> when the dimension is dynamic.</summary>
        public long? DimValue { get; set; }

        /// <summary>The symbolic name of a dynamic dimension, for example <c>batch</c>.</summary>
        public string DimParam { get; set; }

        /// <summary>True when the size is not fixed in the model.</summary>
        public bool IsDynamic => !DimValue.HasValue;

        /// <summary>True when the model gives the dimension a symbolic name.</summary>
        public bool IsNamed => !string.IsNullOrWhiteSpace(DimParam);
    }
}
