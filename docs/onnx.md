# Configure ONNX Runtime sessions

EchoSharp.Onnx.SileroVad and EchoSharp.Onnx.Whisper use the CPU by default. To change thread counts, add an execution provider, or adjust other ONNX Runtime settings, set `ConfigureSessionOptions`. This callback runs once per session, including any session created for warm-up. EchoSharp disposes the options after creating the session. Do not retain or dispose them in the callback.

## Configure CPU inference

The same callback works with model paths and byte arrays.

```csharp
using EchoSharp.Onnx.SileroVad;
using EchoSharp.Onnx.Whisper;
using EchoSharp.SpeechTranscription;
using EchoSharp.VoiceActivityDetection;
using Microsoft.ML.OnnxRuntime;

static void ConfigureCpu(SessionOptions options)
{
    options.IntraOpNumThreads = 2;
    options.AppendExecutionProvider_CPU();
}

var vadFactory = new SileroVadDetectorFactory(new SileroVadOptions("models/silero_vad.onnx")
{
    ConfigureSessionOptions = ConfigureCpu
});
using var detector = vadFactory.CreateVadDetector(new VadDetectorOptions());

using var whisperFactory = new WhisperOnnxSpeechTranscriptorFactory(File.ReadAllBytes("models/whisper.onnx"))
{
    ConfigureSessionOptions = ConfigureCpu
};
using var transcriptor = whisperFactory.Create(new SpeechTranscriptorOptions());
```

With automatic model downloads, set the same property on `SileroVadConfig` or `WhisperOnnxSpeechTranscriptorConfig` before calling `ProvisionAsync`. For Sherpa, use its own model configuration and supported providers.

## Select a GPU provider

Deploy a [native ONNX Runtime build](https://onnxruntime.ai/docs/get-started/with-csharp.html#builds) that includes the selected provider and matches the managed runtime version. EchoSharp brings the CPU package by default. When adding a GPU package, check the published application for conflicting native runtime libraries. If necessary, reference `Microsoft.ML.OnnxRuntime` directly in the application with `ExcludeAssets="all"` at the matching version and reference the chosen GPU package separately.

For NVIDIA GPUs, use `Microsoft.ML.OnnxRuntime.Gpu` with the [required CUDA and cuDNN versions](https://onnxruntime.ai/docs/execution-providers/CUDA-ExecutionProvider.html#requirements). Replace `ConfigureCpu` in the example with this callback.

```csharp
static void ConfigureCuda(SessionOptions options)
{
    options.AppendExecutionProvider_CUDA(0);
}
```

For DirectML on Windows, use `Microsoft.ML.OnnxRuntime.DirectML` and a compatible DirectX 12 adapter. [DirectML requires sequential execution](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html#configuration-options) with memory patterns disabled. Run only one inference at a time per session.

```csharp
static void ConfigureDirectML(SessionOptions options)
{
    options.EnableMemoryPattern = false;
    options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
    options.AppendExecutionProvider_DML(0);
}
```

Provider registration can fail if the required native libraries or device are unavailable. ONNX Runtime may still assign unsupported operators to the CPU. Profile the actual model and hardware to check which operators run on the GPU.
