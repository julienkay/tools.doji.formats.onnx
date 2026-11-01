# ONNX Format Burst Experiment

An experimental Burst parser for ONNX files. It is kept for reference and
benchmarks, and it is not released.

Use `tools.doji.formats.onnx` for production. In an IL2CPP player, this parser
is faster than the span parser only when it decodes packed varints. See
[internal-docs/native-parser.md](../internal-docs/native-parser.md) for the
design and measurements.

All types are internal. `InternalsVisibleTo` exposes them only to
`Doji.Onnx.Burst.Editor.Tests` and the player benchmark assembly
`Doji.Onnx.Burst.Benchmarks`.

`protoc-gen-unity` generates `Runtime/OnnxNative.cs` in the same run as the
base package's parsers. Regenerate all of them together.
