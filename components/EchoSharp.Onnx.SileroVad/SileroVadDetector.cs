// Licensed under the MIT license: https://opensource.org/licenses/MIT

using System.Runtime.CompilerServices;
using EchoSharp.Audio;
using EchoSharp.VoiceActivityDetection;

namespace EchoSharp.Onnx.SileroVad;

internal sealed class SileroVadDetector : IVadDetector
{
    private readonly SileroVadOnnxModel model;
    private readonly float threshold;
    private readonly float negThreshold;
    private readonly int minSpeechSamples;
    private readonly int minSilenceSamples;

    public SileroVadDetector(VadDetectorOptions vadDetectorOptions, SileroVadOptions sileroVadOptions)
    {
        model = new SileroVadOnnxModel(sileroVadOptions);

        threshold = sileroVadOptions.Threshold;
        negThreshold = threshold - sileroVadOptions.ThresholdGap;
        minSpeechSamples = (int)(SileroConstants.SampleRate / 1000 * vadDetectorOptions.MinSpeechDuration.TotalMilliseconds);
        minSilenceSamples = (int)(SileroConstants.SampleRate / 1000 * vadDetectorOptions.MinSilenceDuration.TotalMilliseconds);
    }

    public async IAsyncEnumerable<VadSegment> DetectSegmentsAsync(IAudioSource source, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateSource(source);

        cancellationToken.ThrowIfCancellationRequested();
        var samples = await source.GetSamplesAsync(0, cancellationToken: cancellationToken);
        foreach (var segment in DetectSegments(samples, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return segment;
        }
    }

    private IEnumerable<VadSegment> DetectSegments(Memory<float> samples, CancellationToken cancellationToken)
    {
        int? startingIndex = null;
        int? startingSilenceIndex = null;

        foreach (var (i, prob) in model.GetProbabilities(samples, cancellationToken))
        {
            if (!startingIndex.HasValue)
            {
                if (prob > threshold)
                {
                    startingIndex = i;
                }
                continue;
            }

            // We are in speech
            if (prob > threshold)
            {
                startingSilenceIndex = null;
                continue;
            }

            if (prob > negThreshold)
            {
                // We are still in speech and the current batch is between the threshold and the negative threshold
                // We continue to the next batch
                continue;
            }

            if (startingSilenceIndex == null)
            {
                startingSilenceIndex = i;
                continue;
            }

            var silenceLength = i - startingSilenceIndex.Value;

            if (silenceLength > minSilenceSamples)
            {
                // We have silence after speech exceeding the minimum silence duration
                var length = i - startingIndex.Value;
                if (length >= minSpeechSamples)
                {
                    yield return new VadSegment
                    {
                        StartTime = TimeSpan.FromMilliseconds(startingIndex.Value * 1000d / SileroConstants.SampleRate),
                        Duration = TimeSpan.FromMilliseconds(length * 1000d / SileroConstants.SampleRate)
                    };
                }
                startingIndex = null;
                startingSilenceIndex = null;
            }
        }

        // The last segment if it was already started (might be incomplete for sources that are not yet finished)
        if (startingIndex.HasValue)
        {
            var length = samples.Length - startingIndex.Value;
            if (length >= minSpeechSamples)
            {
                yield return new VadSegment
                {
                    StartTime = TimeSpan.FromMilliseconds(startingIndex.Value * 1000d / SileroConstants.SampleRate),
                    Duration = TimeSpan.FromMilliseconds(length * 1000d / SileroConstants.SampleRate),
                    IsIncomplete = true
                };
            }
        }
    }

    private static void ValidateSource(IAudioSource source)
    {
        if (source.ChannelCount != 1)
        {
            throw new NotSupportedException("Only mono-channel audio is supported. Consider one channel aggregation on the audio source.");
        }

        if (source.SampleRate != 16000)
        {
            throw new NotSupportedException("Only 16 kHz audio is supported. Consider resampling before calling this transcriptor.");
        }
    }

    public void Dispose()
    {
        model.Dispose();
    }
}
