# Native parsing with Burst

## Two paths

The dependency-free span parser and deferred managed-metadata mode are described
in [buffer-parsing.md](buffer-parsing.md). Burst is not the default recommendation
for complete managed output; choose using measurements of the actual workload.

The original `ModelProto.Deserialize(Stream)` and `ProtoReader` remain the
managed reference implementation. `Doji.Onnx.Burst` is an experimental
assembly in the separate package `tools.doji.formats.onnx.burst`, which depends
on Burst and Collections and is not released. All its types are internal; `InternalsVisibleTo` exposes them only to
`Doji.Onnx.Burst.Editor.Tests` and the player benchmark assembly
`Doji.Onnx.Burst.Benchmarks`. It is kept because it measures what a native
scanner gains: in an IL2CPP player, only packed-varint decoding is faster than
the span parser. It introduces
no protobuf library or ONNX Runtime dependency, and the shipped package contains
no Burst code.

The native path has two stages:

1. `NativeOnnxModel.Parse(NativeArray<byte>, Allocator)` runs a synchronous
   Burst job, validates the wire input and creates a native field index.
2. Optional `ToManaged()` creates the original ONNX classes, applying message
   merging, repeated append, scalar last-value and oneof semantics. Callers
   that consume native views can omit this stage and avoid payload copies.

`Load(path, Allocator)` reads a file into owned native memory in bounded chunks
and disposes both the input and index together. It avoids retaining a second
full-sized managed input array. Input preparation is outside parsing in the
benchmarks. The convenience `Deserialize(byte[])`
includes a native input copy; it is not the fastest path for huge inputs.
NativeArray input is limited to `int.MaxValue` bytes. External tensor files
remain separate and are represented by normal ONNX metadata.

## Generated schema and wire reader

`protoc-gen-unity/NativeFileGenerator.cs` emits `tools.doji.formats.onnx.burst/Runtime/OnnxNative.cs`.
The generated schema dispatches explicitly on message type and field number,
with expected wire types in each case. It calls only bounded wire primitives.
No descriptors, reflection or per-field function pointers exist at runtime.

`NativeProtoReader` uses pointer reads with an enclosing-message bound. The
single-byte varint path is inline; the uncommon decoding path is separate.
Fixed-size reads assemble little-endian bits and allow unaligned input.
Packed fixed-width runs validate divisibility without reading every payload
byte. Packed varints are validated and counted eight bytes at a time; carry
state checks ten-byte limits and overflow across block boundaries. A partial
packed varint cannot consume the next field's bytes.

The scanner uses an explicit stack (100 message frames by default, configurable
up to 256), so recursive ONNX types or subgraphs cannot overflow the call stack.
Errors return an error code and offset from the job; the public API disposes
the partial index and throws `InvalidDataException`. Unknown fields and known
fields with mismatched wire types are skipped with the same bounds checks.

Container ownership checks run at job entry. The inner scanner accesses the
index through its UnsafeList pointer; record indices originate exclusively
from the scanner. Input pointer loads are guarded by message and packed bounds.
Packed conversion jobs only read immutable bytes already validated by parsing.

## Ownership and representation

`NativeOnnxModel` owns a growing `NativeList` of 32-byte records and borrows
its input array. Each known field occurrence gets a record with its tag,
payload offset/length or decoded scalar bits, encoding, and the next sibling
index. A packed run needs one record, not one per value. Nested messages use
preorder storage; their next index skips the entire subtree. The root also
has a record. The index's capacity can exceed its live record count as it grows.

`Root` and `field.Message` expose allocation-free enumerators in wire order.
`GetBytes()` returns a borrowed NativeSlice; `GetString()` allocates UTF-8 text.
`GetPackedReader()` yields raw bits without allocations. Duplicate fields
remain visible: native views are a wire-order index, while `ToManaged()` is
the API that resolves merges and oneofs into logical message properties.

Dispose the model before its input. All views become invalid when either is
disposed. Keep input immutable for the entire lifetime, including conversion;
the parser never owns or disposes caller input. As with Unity's native
containers, copied owner structs must not be disposed twice.

The index is efficient for large tensors. It can exceed the original file's
size for graphs dominated by tiny fields. Set `initialFieldCapacity` when an
approximate field count is known to reduce growth allocations.

Managed materialization copies all strings and bytes. Fixed-width packed
values use an endian-aware memory copy to a temporary typed array and bulk
`List.AddRange`; packed varints decode into a pinned typed array in a separate
Burst job, then use the same bulk list path. Unity's List API exposes no writable
span, so these temporary arrays deliberately trade peak memory for throughput.

## Relationship to the tail-call parser article

[Haberman's article](https://blog.reverberate.org/2021/04/21/musttail-efficient-interpreters.html)
describes a C parser using Clang's guaranteed tail calls, small fast handlers
and separate fallback paths. Burst C# exposes no `musttail` guarantee. Using
recursive handler calls as iteration would risk stack overflow, so this parser
uses generated switches and a bounded iterative stack instead. It adopts
direct native access and fast/slow path separation without claiming equivalent
dispatch or performance across workloads.

## Reproduce performance measurements

Close the companion project's Editor. From the repository root:

```powershell
dotnet build protoc-gen-unity -c Release
protoc --plugin=protoc-gen-unity=protoc-gen-unity/bin/Release/net8.0/protoc-gen-unity.exe --unity_out=tools.doji.formats.onnx/Runtime -I onnx onnx/onnx.proto3
dotnet run --project tooling/conformance -c Release
./tooling/benchmarks/Run-UnityBenchmarks.ps1 -EditorPath 'G:/UnityEditor/6000.6.4f1/Editor/Unity.exe'
```

Use `-MiB` (default 512) to scale file sizes and `-Iterations` (default 5) for
the warm median. `-SkipTests` is useful after tests have passed for unchanged
code. The launcher checks process/lock ownership, applies a timeout, validates
fresh results and keeps logs and files in ignored `projects/Onnx/Logs`.

The benchmark writes real synthetic `.onnx` files: approximately 512 MiB of raw
tensors, 128 MiB of packed floats, 64 MiB of mixed-width packed int64 values,
and 204,800 nodes with small fields. It compares the same resident bytes with
the reference parser. The first run compiles Burst and warms both paths.
Each timed iteration starts after an explicit GC. Exact output comparisons run
outside timings. `WasBurstCompiled` must
be true. The correctness suite separately checks every output property.

Current reports distinguish these measurements:

- **Native index:** parse and allocate the field index; exclude view
  consumption/disposal. Raw/fixed payload bytes are borrowed and skipped.
- **Native to managed:** parse, allocate all managed outputs, and dispose
  the index. This measures full model materialization.
- **Managed reference:** original generated stream parser producing the
  same managed types.
- **Span managed:** direct-buffer parsing into the same managed types.
- **Span tensor ranges:** managed metadata with deferred payload ranges.
- **Native byte[] to managed:** includes the native input copy paid by that entry point.
- **File to managed:** for raw tensors, includes cached file reads, input
  preparation and complete managed output for all three parsers.

File generation and first compilation are excluded. Resident-input rows exclude
input preparation; file rows include it. Every tensor byte/value and every node
edge/name/attribute emitted by the fixtures is compared exactly outside timing,
including interior values. A SHA-256 of the reference output is recorded once
for provenance. This replaces the historical count/endpoint checksum. The
independent conformance corpus remains the schema-wide correctness guard.

Reported GB/s uses decimal billions of input bytes per second. Raw/fixed
index/range-only rows record `gigabytesPerSecond = -1`: they skip payloads,
so a rate derived from full file size would be misleading. Packed-varint
indexing validates/counts values; it is not full tensor materialization and
does not demonstrate the article's small-field parsing target.

Managed allocation counts are `-1` when the Unity runtime does not expose the
allocation counter. Runtime/CPU, iterations, field count, digests and timing
scope are recorded with every JSON report, along with backend and safety-check
configuration. The player harness builds a non-development release IL2CPP player:

```powershell
./tooling/benchmarks/Run-PlayerBenchmarks.ps1 -EditorPath 'G:/UnityEditor/6000.6.4f1/Editor/Unity.exe' -Backend IL2CPP
```

It uses an isolated project under ignored Logs, reuses benchmark sources,
validates fresh successful build/player reports and applies timeouts. Run
benchmarks without concurrent builds/tests. File measurements use warm OS
caches, not cold-disk or GPU-ready loading. These are local CPU measurements.

## Current comparison

November 1, 2026, Unity 6000.6.4f1, Burst 2.0.0 / Collections 6.6.0, Intel
i7-4790K, Windows x64, five warm iterations. Times below are milliseconds.
Full-output columns produce identical managed models; the index-only column
does not. Saved reports include exact sizes, digests and min/max samples:
[Mono Editor](../tooling/benchmarks/results/2026-11-01-span-editor.json),
[IL2CPP player](../tooling/benchmarks/results/2026-11-01-span-il2cpp.json).

| IL2CPP workload | Stream reference | Managed span | Burst index only | Burst to managed, native input | Burst byte[] entry, including input copy |
|---|---:|---:|---:|---:|---:|
| Raw tensors, 535.8 MB | 145.67 | 179.94 | 0.16 (payload skipped) | 154.05 | 224.97 |
| Packed float, 133.2 MB | 2919.44 | 94.76 | 0.07 (payload skipped) | 90.86 | 112.98 |
| Packed int64, 67.1 MB | 821.25 | 635.67 | 14.70 | 346.55 | 337.75 |
| 204,800 nodes, 11.7 MB | 567.04 | 407.38 | 77.91 | 501.26 | 463.12 |

| Mono Editor workload | Stream reference | Managed span | Burst index only | Burst to managed, native input | Burst byte[] entry, including input copy |
|---|---:|---:|---:|---:|---:|
| Raw tensors | 131.29 | 131.06 | 0.18 (payload skipped) | 135.59 | 201.64 |
| Packed float | 2115.93 | 134.35 | 0.08 (payload skipped) | 135.50 | 167.53 |
| Packed int64 | 1161.02 | 716.75 | 16.11 | 300.79 | 309.61 |
| 204,800 nodes | 799.72 | 559.05 | 70.74 | 852.67 | 899.30 |

Raw-file loading into complete managed output, including cached reads,
input preparation and parsing:

| Backend | Stream file | Span file | Native file to managed |
|---|---:|---:|---:|
| Mono Editor | 216.22 ms | 366.92 ms | 310.44 ms |
| IL2CPP player | 264.47 ms | 337.70 ms | 309.38 ms |

These results support narrower conclusions than the original comparison:

- Packed-float gains mostly come from bulk copies: spans and Burst are close.
- Native packed-int64 decoding still beats the current span implementation.
- Spans are fastest for complete managed output in the small-node workload.
- The raw-tensor gain does not survive corrected comparisons. The reference
  is fastest for raw-file loading here; native byte[] input copying costs time.
- The small-field goal remains unmet. The IL2CPP index alone takes 77.91 ms
  for 1.84 million fields, about 0.15 GB/s, before materialization. A 3+ GB/s
  raw-copy result is not evidence of matching the blog's small-field parser.
- Backend comparisons do not isolate safety-check cost: both scripting backend
  and check configuration change. Some byte[] medians appear faster despite
  additional work; the min/max samples show variability, not negative copy cost.

## Historical comparison

The [earlier report](../tooling/benchmarks/results/2026-11-01-unity-6000.6.4f1.json)
is retained for provenance. It lacked an optimized managed baseline, excluded
native input preparation and used a weaker count/endpoint checksum. Raw/fixed
index rates in its JSON have been suppressed because payloads were skipped.
The current comparison supersedes its performance conclusions. The blog's
small-field goal was not met in that run either.

The synthetic files remain under `projects/Onnx/Logs/OnnxBenchmarks`: `raw.onnx`,
`floats.onnx`, `varints.onnx` and `nodes.onnx`. Generated tensors have unique
names and matching shapes; the node workload is a connected LeakyRelu chain.

Validation includes focused wire tests, the 128-model official corpus, full
fixture comparisons, a successful IL2CPP release build and a sparse-file native
read from a 3 GiB offset. Generator output is compared byte-for-byte after
regeneration. CPU parsing results do not establish GPU-ready loading performance.

The current source passes 130 EditMode tests on Unity 6000.6.4f1 and 6000.3.10f1,
25 of them in the Burst package (Burst 1.8.26 / Collections 2.6.3 on 6000.3), and
all 105 base tests in a separate 6000.3 project without the Burst package. The build-time oracle also compares
the stream and span parsers independently against Google.Protobuf for 128 models.
