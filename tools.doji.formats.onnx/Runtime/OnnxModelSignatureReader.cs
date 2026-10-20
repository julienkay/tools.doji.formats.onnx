using System;
using System.Collections.Generic;
using System.IO;

namespace Doji.ONNX
{
    /// <summary>
    /// Reads the graph inputs of an ONNX model without loading weights or node payloads.
    /// </summary>
    /// <remarks>
    /// Streams the protobuf wire format and seeks past every field it does not need,
    /// so reading a multi-gigabyte model touches only a few kilobytes.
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
                throw new InvalidDataException("ONNX signature reading requires a seekable stream.");

            while (stream.Position < stream.Length)
            {
                uint tag = ProtoReader.ReadVarint32(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 7)
                    return ReadGraphSignature(stream, wireType);

                SkipField(stream, wireType);
            }

            return new OnnxModelSignature();
        }

        static OnnxModelSignature ReadGraphSignature(Stream stream, int wireType)
        {
            RequireWireType(wireType, 2, "ModelProto.graph");

            long end = ReadLengthDelimitedEnd(stream);
            var inputs = new List<OnnxModelInputSignature>();
            var initializerNames = new HashSet<string>(StringComparer.Ordinal);

            try
            {
                while (stream.Position < end)
                {
                    uint tag = ProtoReader.ReadVarint32(stream);
                    int field = (int)(tag >> 3);
                    int fieldWireType = (int)(tag & 7);
                    switch (field)
                    {
                        case 5:
                            var initializerName = ReadInitializerName(stream, fieldWireType);
                            if (!string.IsNullOrEmpty(initializerName))
                                initializerNames.Add(initializerName);
                            break;
                        case 11:
                            var input = ReadValueInfo(stream, fieldWireType);
                            if (!string.IsNullOrEmpty(input.Name))
                                inputs.Add(input);
                            break;
                        default:
                            SkipField(stream, fieldWireType);
                            break;
                    }
                }
            }
            finally
            {
                stream.Position = end;
            }

            var filteredInputs = new List<OnnxModelInputSignature>();
            foreach (var input in inputs)
            {
                if (!initializerNames.Contains(input.Name))
                    filteredInputs.Add(input);
            }

            return new OnnxModelSignature { Inputs = filteredInputs.ToArray() };
        }

        static string ReadInitializerName(Stream stream, int wireType)
        {
            RequireWireType(wireType, 2, "GraphProto.initializer");

            long end = ReadLengthDelimitedEnd(stream);
            string name = null;
            try
            {
                while (stream.Position < end)
                {
                    uint tag = ProtoReader.ReadVarint32(stream);
                    int field = (int)(tag >> 3);
                    int fieldWireType = (int)(tag & 7);
                    if (field == 8)
                        name = ProtoReader.ReadString(stream);
                    else
                        SkipField(stream, fieldWireType);
                }
            }
            finally
            {
                stream.Position = end;
            }

            return name;
        }

        static OnnxModelInputSignature ReadValueInfo(Stream stream, int wireType)
        {
            RequireWireType(wireType, 2, "GraphProto.input");

            long end = ReadLengthDelimitedEnd(stream);
            var input = new OnnxModelInputSignature();
            try
            {
                while (stream.Position < end)
                {
                    uint tag = ProtoReader.ReadVarint32(stream);
                    int field = (int)(tag >> 3);
                    int fieldWireType = (int)(tag & 7);
                    switch (field)
                    {
                        case 1:
                            input.Name = ProtoReader.ReadString(stream);
                            break;
                        case 2:
                            ReadTypeProto(stream, fieldWireType, input);
                            break;
                        default:
                            SkipField(stream, fieldWireType);
                            break;
                    }
                }
            }
            finally
            {
                stream.Position = end;
            }

            return input;
        }

        static void ReadTypeProto(Stream stream, int wireType, OnnxModelInputSignature input)
        {
            RequireWireType(wireType, 2, "ValueInfoProto.type");

            long end = ReadLengthDelimitedEnd(stream);
            try
            {
                while (stream.Position < end)
                {
                    uint tag = ProtoReader.ReadVarint32(stream);
                    int field = (int)(tag >> 3);
                    int fieldWireType = (int)(tag & 7);
                    if (field == 1)
                        ReadTensorType(stream, fieldWireType, input);
                    else
                        SkipField(stream, fieldWireType);
                }
            }
            finally
            {
                stream.Position = end;
            }
        }

        static void ReadTensorType(Stream stream, int wireType, OnnxModelInputSignature input)
        {
            RequireWireType(wireType, 2, "TypeProto.tensor_type");

            long end = ReadLengthDelimitedEnd(stream);
            try
            {
                while (stream.Position < end)
                {
                    uint tag = ProtoReader.ReadVarint32(stream);
                    int field = (int)(tag >> 3);
                    int fieldWireType = (int)(tag & 7);
                    switch (field)
                    {
                        case 1:
                            input.ElementType = (int)ProtoReader.ReadVarint32(stream);
                            break;
                        case 2:
                            input.Dimensions = ReadTensorShape(stream, fieldWireType);
                            break;
                        default:
                            SkipField(stream, fieldWireType);
                            break;
                    }
                }
            }
            finally
            {
                stream.Position = end;
            }
        }

        static OnnxModelDimension[] ReadTensorShape(Stream stream, int wireType)
        {
            RequireWireType(wireType, 2, "TensorType.shape");

            long end = ReadLengthDelimitedEnd(stream);
            var dimensions = new List<OnnxModelDimension>();
            try
            {
                while (stream.Position < end)
                {
                    uint tag = ProtoReader.ReadVarint32(stream);
                    int field = (int)(tag >> 3);
                    int fieldWireType = (int)(tag & 7);
                    if (field == 1)
                        dimensions.Add(ReadDimension(stream, fieldWireType, dimensions.Count));
                    else
                        SkipField(stream, fieldWireType);
                }
            }
            finally
            {
                stream.Position = end;
            }

            return dimensions.ToArray();
        }

        static OnnxModelDimension ReadDimension(Stream stream, int wireType, int index)
        {
            RequireWireType(wireType, 2, "TensorShapeProto.dim");

            long end = ReadLengthDelimitedEnd(stream);
            var dimension = new OnnxModelDimension { Index = index };
            try
            {
                while (stream.Position < end)
                {
                    uint tag = ProtoReader.ReadVarint32(stream);
                    int field = (int)(tag >> 3);
                    int fieldWireType = (int)(tag & 7);
                    switch (field)
                    {
                        case 1:
                            dimension.DimValue = (long)ProtoReader.ReadVarint64(stream);
                            break;
                        case 2:
                            dimension.DimParam = ProtoReader.ReadString(stream);
                            break;
                        default:
                            SkipField(stream, fieldWireType);
                            break;
                    }
                }
            }
            finally
            {
                stream.Position = end;
            }

            return dimension;
        }

        static long ReadLengthDelimitedEnd(Stream stream)
        {
            ulong length = ProtoReader.ReadVarint64(stream);
            if (length > long.MaxValue)
                throw new InvalidDataException("Length-delimited protobuf field is too large.");

            long end = checked(stream.Position + (long)length);
            if (end > stream.Length)
                throw new EndOfStreamException();

            return end;
        }

        static void SkipField(Stream stream, int wireType)
        {
            switch (wireType)
            {
                case 0:
                    ProtoReader.ReadVarint64(stream);
                    break;
                case 1:
                    stream.Seek(8, SeekOrigin.Current);
                    break;
                case 2:
                    stream.Position = ReadLengthDelimitedEnd(stream);
                    break;
                case 5:
                    stream.Seek(4, SeekOrigin.Current);
                    break;
                default:
                    throw new InvalidDataException($"Unknown protobuf wire type: {wireType}.");
            }
        }

        static void RequireWireType(int actualWireType, int expectedWireType, string fieldName)
        {
            if (actualWireType != expectedWireType)
                throw new InvalidDataException($"{fieldName} has wire type {actualWireType}; expected {expectedWireType}.");
        }
    }

    /// <summary>
    /// The runtime inputs of an ONNX graph, as read by <see cref="OnnxModelSignatureReader"/>.
    /// </summary>
    [Serializable]
    public sealed class OnnxModelSignature
    {
        /// <summary>Graph inputs, excluding inputs that are backed by an initializer.</summary>
        public OnnxModelInputSignature[] Inputs { get; set; } = Array.Empty<OnnxModelInputSignature>();
    }

    /// <summary>One tensor input of an ONNX graph.</summary>
    [Serializable]
    public sealed class OnnxModelInputSignature
    {
        /// <summary>The input name from <c>ValueInfoProto.name</c>.</summary>
        public string Name { get; set; }

        /// <summary>The <c>TensorProto.DataType</c> value of the input element type.</summary>
        public int ElementType { get; set; }

        /// <summary>The input shape, in declaration order.</summary>
        public OnnxModelDimension[] Dimensions { get; set; } = Array.Empty<OnnxModelDimension>();
    }

    /// <summary>One dimension of an ONNX input shape.</summary>
    [Serializable]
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
