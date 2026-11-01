using System;
using System.Collections.Generic;
using System.IO;

namespace Doji.ONNX
{
    /// <summary>
    /// Reads external tensor data for one model. Each external file is validated
    /// and opened once, then reused for every tensor stored in it. Dispose the
    /// reader to close the files. Not thread-safe: use one reader per thread.
    /// </summary>
    public sealed class OnnxExternalDataReader : IDisposable
    {
        const int SpanChunkBytes = 1024 * 1024;
        readonly string m_Root;
        // Location to open file and its length, read once.
        readonly Dictionary<string, (FileStream Stream, long Length)> m_Files =
            new Dictionary<string, (FileStream, long)>(StringComparer.Ordinal);
        bool m_Disposed;

        /// <param name="modelDirectory">The directory of the .onnx file. External locations must stay inside it.</param>
        public OnnxExternalDataReader(string modelDirectory)
        {
            if (modelDirectory == null) throw new ArgumentNullException(nameof(modelDirectory));
            m_Root = Path.GetFullPath(modelDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
        }

        /// <summary>
        /// Reads stored bytes into <paramref name="destination"/>, starting
        /// <paramref name="tensorByteOffset"/> bytes into the tensor. Bytes are not converted.
        /// Prefer the byte[] overload on Mono, where Stream.Read(Span) copies through a temporary buffer.
        /// </summary>
        public void Read(OnnxTensorData tensor, Span<byte> destination, long tensorByteOffset = 0)
        {
            var stream = Seek(tensor, destination.Length, tensorByteOffset);
            while (!destination.IsEmpty)
            {
                // Bound the temporary buffer some runtimes use for Stream.Read(Span).
                int read = stream.Read(destination.Slice(0, Math.Min(SpanChunkBytes, destination.Length)));
                if (read == 0) throw new EndOfStreamException("External tensor file ended early.");
                destination = destination.Slice(read);
            }
        }

        /// <summary>Reads stored bytes into <paramref name="count"/> bytes of <paramref name="destination"/> at <paramref name="index"/>.</summary>
        public void Read(OnnxTensorData tensor, byte[] destination, int index, int count, long tensorByteOffset = 0)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (index < 0 || count < 0 || count > destination.Length - index)
                throw new ArgumentOutOfRangeException(nameof(count), "Index and count must describe a range inside the destination.");
            var stream = Seek(tensor, count, tensorByteOffset);
            while (count > 0)
            {
                int read = stream.Read(destination, index, count);
                if (read == 0) throw new EndOfStreamException("External tensor file ended early.");
                index += read;
                count -= read;
            }
        }

        /// <summary>Reads stored bytes into the whole <paramref name="destination"/>.</summary>
        public void Read(OnnxTensorData tensor, byte[] destination, long tensorByteOffset = 0)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            Read(tensor, destination, 0, destination.Length, tensorByteOffset);
        }

        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            foreach (var file in m_Files.Values) file.Stream.Dispose();
            m_Files.Clear();
        }

        // Validates the range and positions the file at the first byte to read.
        FileStream Seek(OnnxTensorData tensor, long byteCount, long tensorByteOffset)
        {
            if (m_Disposed) throw new ObjectDisposedException(nameof(OnnxExternalDataReader));
            if (tensor == null) throw new ArgumentNullException(nameof(tensor));
            if (tensorByteOffset < 0) throw new ArgumentOutOfRangeException(nameof(tensorByteOffset));
            var range = tensor.GetExternalRange();
            var (stream, fileLength) = Open(range.Location);
            if (range.Offset > fileLength) throw new InvalidDataException("External tensor starts beyond its file.");
            long available = range.Length ?? (fileLength - range.Offset);
            if (available > fileLength - range.Offset) throw new InvalidDataException("External tensor exceeds its file.");
            if (tensorByteOffset > available || byteCount > available - tensorByteOffset)
                throw new InvalidDataException("Destination read exceeds the external tensor range.");
            stream.Position = range.Offset + tensorByteOffset;
            return stream;
        }

        (FileStream Stream, long Length) Open(string location)
        {
            if (m_Files.TryGetValue(location, out var file)) return file;
            // No FileOptions.SequentialScan: on Windows it made repeat loads of cached files about 3.5x slower.
            var stream = new FileStream(Resolve(location), FileMode.Open, FileAccess.Read, FileShare.Read);
            file = (stream, stream.Length);
            m_Files.Add(location, file);
            return file;
        }

        string Resolve(string location)
        {
            if (Path.IsPathRooted(location)) throw new InvalidDataException("External tensor location must be relative.");
            foreach (string part in location.Split('/', '\\'))
                if (part == "..") throw new InvalidDataException("External tensor location cannot contain parent components.");
            string path = Path.GetFullPath(Path.Combine(m_Root, location.Replace('\\', Path.DirectorySeparatorChar)));
            var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!path.StartsWith(m_Root, comparison)) throw new InvalidDataException("External tensor location escaped its directory.");
            return path;
        }
    }
}
