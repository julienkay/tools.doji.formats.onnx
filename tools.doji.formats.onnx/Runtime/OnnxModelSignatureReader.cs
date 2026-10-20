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

            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 5 && wireType == 2)
                {
                    string initializerName = ReadInitializerName(stream, ProtoReader.ReadLengthDelimitedEnd(stream, end));
                    if (!string.IsNullOrEmpty(initializerName))
                        initializerNames.Add(initializerName);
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
            return new OnnxModelSignature { Inputs = runtimeInputs.ToArray() };
        }

        static string ReadInitializerName(Stream stream, long end)
        {
            string name = null;
            while (stream.Position < end)
            {
                uint tag = ProtoReader.ReadTag(stream);
                int field = (int)(tag >> 3);
                int wireType = (int)(tag & 7);
                if (field == 8 && wireType == 2)
                    name = ProtoReader.ReadString(stream, end);
                else
                    ProtoReader.SkipField(stream, wireType, end);
            }

            ProtoReader.ExpectEnd(stream, end);
            return name;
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
