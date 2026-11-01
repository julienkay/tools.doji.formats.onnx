using System;
using UnityEngine;

namespace Doji.ONNX.Benchmarks
{
    public static class PlayerBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Run()
        {
            try
            {
                Editor.Tests.Burst.NativeParserBenchmarks.Run();
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Application.Quit(1);
            }
        }
    }
}
