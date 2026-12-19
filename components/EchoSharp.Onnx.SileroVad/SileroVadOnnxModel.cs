// Licensed under the MIT license: https://opensource.org/licenses/MIT

using Microsoft.ML.OnnxRuntime;

namespace EchoSharp.Onnx.SileroVad;

internal sealed class SileroVadOnnxModel : IDisposable
{
    private static readonly string[] inputNames = ["input", "state", "sr"];
    private static readonly string[] outputNames = ["output", "stateN"];
    private readonly InferenceSession session;

    public SileroVadOnnxModel(SileroVadOptions options)
    {
        using var sessionOptions = new SessionOptions
        {
            InterOpNumThreads = 1,
            IntraOpNumThreads = 1
        };
        options.ConfigureSessionOptions?.Invoke(sessionOptions);
        session = options.ModelPath != null
            ? new InferenceSession(options.ModelPath, sessionOptions)
            : new InferenceSession(options.ModelBytes, sessionOptions);
    }

    public void Dispose() => session.Dispose();

    public IEnumerable<(int Index, float Probability)> GetProbabilities(Memory<float> samples, CancellationToken cancellationToken)
    {
        // Pin only the fixed-size working buffers, once per pass. The iterator owns the
        // tensors so early disposal, cancellation and inference errors release every pin.
        var input = new float[SileroConstants.ContextSize + SileroConstants.BatchSize];
        var state = new float[SileroConstants.StateSize];
        var pendingState = new float[SileroConstants.StateSize];
        var output = new float[SileroConstants.OutputSize];
        using var runOptions = new RunOptions();
        using var inputTensor = OrtValue.CreateTensorValueFromMemory(input, [1, input.Length]);
        using var stateTensor = OrtValue.CreateTensorValueFromMemory(state, [2, 1, 128]);
        using var sampleRateTensor = OrtValue.CreateTensorValueFromMemory(new long[] { SileroConstants.SampleRate }, [1]);
        using var outputTensor = OrtValue.CreateTensorValueFromMemory(output, [1, output.Length]);
        using var pendingStateTensor = OrtValue.CreateTensorValueFromMemory(pendingState, [2, 1, 128]);
        OrtValue[] inputs = [inputTensor, stateTensor, sampleRateTensor];
        OrtValue[] outputs = [outputTensor, pendingStateTensor];

        for (var i = 0; i <= samples.Length - SileroConstants.BatchSize; i += SileroConstants.BatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The first window starts with zero context. Subsequent windows include
            // the tail of the previous batch and its recurrent state.
            var context = i == 0 ? 0 : SileroConstants.ContextSize;
            samples.Span.Slice(i - context, SileroConstants.BatchSize + context)
                .CopyTo(input.AsSpan(SileroConstants.ContextSize - context));
            pendingState.AsSpan().CopyTo(state);
            session.Run(runOptions, inputNames, inputs, outputNames, outputs);
            yield return (i, output[0]);
        }
    }
}
