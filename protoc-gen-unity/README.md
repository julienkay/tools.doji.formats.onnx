goal:
- parsing with no dependency on Google.Protobuf
- no Reflection
- works on all platforms that Unity supports

- no serializing, only deserialize for now,
- none of the more advanced protobuf features like 'unknown fields'

Non-Goals
- neither more memory efficient nor more performant than Google.Protobuf

Roadmap:
- even if performance is not a main goal, it would be interesting to write a version of the compiler plugin that emits Unity-specific deserialization code. Specifically ibe that uses NativeStream APIs to deserializue protobuf messages into a representation that can be passed to Unity APIs that take NativeArrays (like some Mesh, Texture, ComputeBuffer APIs). The benefits of this could be more memor efficiency