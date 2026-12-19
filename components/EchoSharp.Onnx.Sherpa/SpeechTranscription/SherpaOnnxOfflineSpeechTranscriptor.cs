// Licensed under the MIT license: https://opensource.org/licenses/MIT

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using EchoSharp.Audio;
using EchoSharp.Config;
using EchoSharp.Onnx.Sherpa.Internals;
using EchoSharp.SpeechTranscription;
using SherpaOnnx;

namespace EchoSharp.Onnx.Sherpa.SpeechTranscription;

internal sealed partial class SherpaOnnxOfflineSpeechTranscriptor(SherpaProvider<OfflineRecognizer> recognizers, SherpaProvider<SilenceAudioSource> silenceSources) : ISpeechTranscriptor
{
    // The managed array overload would submit the entire rented buffer, including unused capacity.
    [LibraryImport("sherpa-onnx-c-api", EntryPoint = "SherpaOnnxAcceptWaveformOffline")]
    private static partial void AcceptWaveform(IntPtr handle, int sampleRate, IntPtr samples, int n);

    public void Dispose()
    {
    }

    public async IAsyncEnumerable<TranscriptSegment> TranscribeAsync(IAudioSource source, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var sampleRate = checked((int)source.SampleRate);
        var recognizer = recognizers.Get(sampleRate);

        var samplesMemory = await source.GetSamplesAsync(0, cancellationToken: cancellationToken);

        using var stream = recognizer.CreateStream();

        var padding = checked((int)silenceSources.Get(sampleRate).FramesCount);
        AddWaveData(stream, sampleRate, samplesMemory.Span, padding);
        recognizer.Decode(stream);

        var result = stream.Result;
        var text = result.Text;
        var tokens = result.Tokens;
        var timeStamps = result.Timestamps;
        var transcriptSegment = new TranscriptSegment()
        {
            Text = text
        };

        var samplesDuration = TimeSpan.FromSeconds(samplesMemory.Length / (double)source.SampleRate);
        if (tokens != null || timeStamps != null)
        {
            var tokensLength = (tokens != null && timeStamps != null)
                ? Math.Min(tokens.Length, timeStamps.Length)
                : tokens != null
                        ? tokens.Length
                        : timeStamps!.Length;
            var tokensList = new List<TranscriptToken>(tokensLength);
            var startTime = TimeSpan.Zero;

            for (var i = 1; i < tokensLength; i++)
            {
                tokensList.Add(new TranscriptToken()
                {
                    Text = tokens?[i - 1],
                    StartTime = timeStamps != null ? TimeSpan.FromSeconds(timeStamps[i - 1]) : TimeSpan.Zero,
                    Duration = timeStamps != null ? TimeSpan.FromSeconds(timeStamps[i]) - TimeSpan.FromSeconds(timeStamps[i - 1]) : TimeSpan.Zero
                });
            }

            if (tokensLength != 0)
            {
                startTime = timeStamps != null ? TimeSpan.FromSeconds(timeStamps[0]) : TimeSpan.Zero;

                var lastStartTime = timeStamps != null ? TimeSpan.FromSeconds(timeStamps[tokensLength - 1]) : TimeSpan.Zero;
                tokensList.Add(new TranscriptToken()
                {
                    Text = tokens?[tokensLength - 1],
                    StartTime = lastStartTime,
                    Duration = samplesDuration - lastStartTime
                });
            }

            transcriptSegment.Tokens = tokensList;
            transcriptSegment.Duration = samplesDuration - startTime;
            transcriptSegment.StartTime = startTime;
        }
        else
        {
            transcriptSegment.Duration = samplesDuration;
            transcriptSegment.StartTime = TimeSpan.Zero;
        }

        yield return transcriptSegment;
    }

    private static unsafe void AddWaveData(OfflineStream stream, int sampleRate, ReadOnlySpan<float> samples, int padding)
    {
        // Sherpa finalizes an offline stream on the first call. Submit the full
        // utterance and its trailing silence together, even for short segments.
        var length = checked(samples.Length + padding);
        var buffer = ArrayPool<float>.Shared.Rent(length);
        try
        {
            samples.CopyTo(buffer);
            buffer.AsSpan(samples.Length, padding).Clear();
            fixed (float* samplesPtr = buffer)
            {
                AcceptWaveform(stream.Handle, sampleRate, (IntPtr)samplesPtr, length);
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer, ArrayPoolConfig.ClearOnReturn);
        }
    }
}
