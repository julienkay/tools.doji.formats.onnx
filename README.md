# ONNX Format

Reads ONNX model files in C#, with no protobuf library and no ONNX Runtime. Works on every Unity platform, including IL2CPP and Web builds.

[OpenUPM](https://openupm.com/packages/tools.doji.formats.onnx/) · [Documentation](https://docs.doji-tech.com/tools.doji.formats.onnx/) · [Changelog](tools.doji.formats.onnx/CHANGELOG.md) · [More packages](https://www.doji-tech.com/)

## Installation

<details>
<summary>Install from OpenUPM</summary>

1. In **Edit > Project Settings > Package Manager**, add a scoped registry:
   - Name: `OpenUPM`
   - URL: `https://package.openupm.com`
   - Scope: `tools.doji`
2. In **Window > Package Manager**, open **My Registries** and install **ONNX Format**.

Or, with the [OpenUPM CLI](https://openupm.com/docs/getting-started-cli.html): `openupm add tools.doji.formats.onnx`

</details>

## Usage

```csharp
using Doji.ONNX;

using var stream = File.OpenRead("model.onnx");
ModelProto model = ModelProto.Deserialize(stream);

foreach (NodeProto node in model.Graph.Node)
    Debug.Log($"{node.OpType}: {string.Join(", ", node.Input)} -> {string.Join(", ", node.Output)}");
```

Two more readers save memory. `OnnxModelData` leaves the tensor data in the file buffer, so weights go straight to their final storage. `OnnxModelSignatureReader` reads only the graph inputs: a few kilobytes, even of a multi-gigabyte model. The [package README](tools.doji.formats.onnx/README.md) compares the readers and covers external data.

The package reads ONNX files. It doesn't write them or run models: [ONNX Model Loader](https://github.com/julienkay/tools.doji.onnx-model-loader) builds on it to turn them into Unity Inference Engine models.

## Development

Open `projects/Onnx` in Unity to work on the package and run its EditMode tests.

## Acknowledgements

- [ONNX](https://github.com/onnx/onnx), whose `onnx.proto3` schema the deserializers are generated from.

---

<sub>Made by [Doji Technologies](https://www.doji-tech.com/)</sub>
