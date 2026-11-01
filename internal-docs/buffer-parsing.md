# Buffer parsing and tensor storage

`OnnxSpan.cs` is generated alongside the unchanged `Onnx.cs` stream reference.
Both populate the same `sealed partial` message types. The new overload is
`Deserialize(ReadOnlySpan<byte>, int maxDepth = 100)`; `ModelProto.Load(path)`
reads a managed input buffer and invokes it. Neither requires Burst.

`ProtoSpanReader` holds the input span, position, enclosing-message limit and
depth. Every primitive is bounded. Varints have an inline single-byte path,
a separate multi-byte path, and checked ten-byte/uint64 limits. Packed varints
use the packed end as their own bound. Strings decode directly from spans;
bytes copy once into their output array. Generated fixed-width packed reads
validate divisibility and use `MemoryMarshal.Cast(...).ToArray()` plus bulk
`List.AddRange`, reversing element bits on big-endian machines. These temporary
arrays trade memory for bulk-copy speed; gains must not be attributed to Burst.

## Deferred tensors

`OnnxModelData.Parse(byte[])` (or `ReadOnlyMemory<byte>`) uses the same
generated parser with an internal range collector. It returns normal managed
metadata plus one `OnnxTensorData` per tensor object. Tensor data fields 4, 5,
6, 7, 9, 10 and 11 are validated and recorded instead of populated. Dims, type,
external-data entries, names and all other metadata are materialized normally.
Capturing occurs in tensors nested anywhere in the generated schema, including
attributes and sparse tensors. Singular tensor merges retain object identity and
append repeated payloads; raw_data uses last-value semantics.

Each range has the field number, wire type, offset and length of encoded data.
Offsets are relative to the supplied memory, and exclude field tags and length
prefixes. The result is explicitly metadata-only: RawData is null and typed
data lists are empty. The full-materialization span API is unchanged by this mode.

## Consuming tensor data

The API is pull-based. A model loader converts node by node and holds a
`TensorProto`, so `TryGetData(TensorProto)` maps that object to its
`OnnxTensorData`. Every tensor the parser completes is in the map, also tensors
without data. Lookup uses object identity: generated messages do not override
`Equals`. All metadata is complete when `Parse` returns, so names, shapes and
types that follow data on the wire are available before any data is read.

- `TryGetRawBytes(out ArraySegment<byte>)` returns raw_data without a copy when
  raw_data is the only data field and the input is a managed array. Unity
  Inference Engine stores constant weights as `ArraySegment<byte>`, so float32
  and int32 weights can go to it with no copy.
- `DecodedByteLength` and `DecodeTo(Span<byte>)` write any inline encoding in
  the raw_data layout: row-major, little-endian elements, 4-bit types packed two
  per byte. Fixed-width payloads are copied; varints are decoded and narrowed to
  the element size of the data type (`int32_data` holds one 8-bit or 16-bit
  value, or one byte of two 4-bit values, per entry). The output does not depend
  on host byte order. The destination must be exactly `DecodedByteLength` bytes.
- `Payloads` and `GetEncodedPayload` stay public for string tensors and for
  consumers that need the encoded form.

Validation happens on use, not in `Parse`: data in more than one field, or a
field that does not match the data type, throws `InvalidDataException`. String
tensors throw `NotSupportedException` from the decode methods. External tensors
throw `InvalidOperationException`; use `ReadExternalTo`.

Raw segments and payloads borrow the input; callers must not mutate it.
Retaining any of them retains the whole buffer. Callers can keep `Model` and
their own tensor storage while releasing `OnnxModelData` to let the input be
collected. Raw offsets are not aligned to the element size. That is fine for
x86, ARM64 and WebAssembly loads, but do not promise an aligned typed view.

`Span<byte>` destinations cover managed arrays, `NativeArray<byte>.AsSpan()`
and memory from `GraphicsBuffer.LockBufferForWrite`. The package needs no
destination interface and no Burst dependency for that. GPU allocation, layout
conversion and upload stay in the model loader.

## External data

External files are raw tensor bytes described by ONNX `external_data` entries.
`GetExternalRange()` resolves decimal offset/length metadata with 64-bit bounds;
it does not open the file. Missing length stays null. See the
[ONNX external data specification](https://onnx.ai/onnx/repo-docs/ExternalData).

`OnnxExternalDataReader(modelDirectory)` reads stored bytes without conversion
into a `Span<byte>` or a `byte[]` range. It rejects rooted locations, `..`
components and paths that resolve outside the model directory. It validates
file size, tensor range and destination size. `tensorByteOffset` is 64-bit, so a
tensor larger than one destination (or than 2 GiB) can be read in chunks.

The reader validates each location once and keeps one open `FileStream` (and
its length) per external file until it is disposed. It is not thread-safe.
`OnnxTensorData.ReadExternalTo` wraps a reader for a single tensor. Measured in
the model loader on MiniLM with 102 external tensors (86 MiB), reads alone:

- opening the file once per tensor cost about 39 ms;
- `Read(Span<byte>)` cost about 20 ms more than `Read(byte[])`, because Unity's
  Mono `FileStream` has no span read and copies through a pooled buffer;
- `FileOptions.SequentialScan` made repeat loads of cached files on Windows
  about 3.5x slower, so files are opened without it.

Span reads go in 1 MiB slices to bound that pooled buffer. Array reads call
`Stream.Read(byte[], ...)` directly. A sparse-file test reads from a 3 GiB file
offset without allocating a multi-gigabyte buffer.

CPU parser timings do not establish GPU loading performance. Measure end to end
in the model loader: file to Inference Engine `Model`, with time and peak memory.
