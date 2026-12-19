// Licensed under the MIT license: https://opensource.org/licenses/MIT

using Microsoft.ML.OnnxRuntime;

namespace EchoSharp.Onnx.SileroVad;

public class SileroVadOptions
{
    /// <summary>
    /// Configures each new ONNX Runtime session before loading the model.
    /// EchoSharp owns and disposes the options. Do not retain or dispose them.
    /// </summary>
    public Action<SessionOptions>? ConfigureSessionOptions { get; set; }

    public SileroVadOptions(string modelPath)
    {
        ModelPath = modelPath;
        ModelBytes = [];
    }

    public SileroVadOptions(byte[] modelBytes)
    {
        ModelBytes = modelBytes;
    }

    public string? ModelPath { get; set; }

    public float ThresholdGap { get; set; } = 0.15f;

    public float Threshold { get; set; } = 0.5f;
    public byte[] ModelBytes { get; set; }
}
