// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.SpeechTranscription;
using Microsoft.ML.OnnxRuntime;

namespace EchoSharp.Onnx.Whisper;

/// <summary>
/// Factory for creating instances of a transcriptor that uses ONNX models to transcribe speech.
/// </summary>
/// <remarks>
/// For now, it has limited support with ONNX Models available here: https://huggingface.co/khmyznikov/whisper-int8-cpu-ort.onnx
/// </remarks>
public sealed class WhisperOnnxSpeechTranscriptorFactory : ISpeechTranscriptorFactory
{
    private readonly string? modelPath;
    private readonly byte[]? modelBytes;

    public WhisperOnnxSpeechTranscriptorFactory(string modelPath)
    {
        this.modelPath = modelPath;
    }

    public WhisperOnnxSpeechTranscriptorFactory(byte[] modelBytes)
    {
        this.modelBytes = modelBytes;
    }

    /// <summary>
    /// Configures each new ONNX Runtime session before loading the model.
    /// EchoSharp owns and disposes the options. Do not retain or dispose them.
    /// </summary>
    public Action<SessionOptions>? ConfigureSessionOptions { get; init; }

    public ISpeechTranscriptor Create(SpeechTranscriptorOptions options)
    {
        using var sessionOptions = new SessionOptions();
        ConfigureSessionOptions?.Invoke(sessionOptions);
        sessionOptions.RegisterOrtExtensions();

        // ONNX Runtime appends CPU fallback after the explicitly configured providers.
        var session = modelPath != null
            ? new InferenceSession(modelPath, sessionOptions)
            : new InferenceSession(modelBytes!, sessionOptions);
        return new WhisperOnnxSpeechTranscriptor(session, options);
    }

    public void Dispose()
    {
    }
}
