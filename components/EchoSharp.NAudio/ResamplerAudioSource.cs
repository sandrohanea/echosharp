// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.Audio;
using NAudio.Dsp;

namespace EchoSharp.NAudio;
public sealed class ResamplerAudioSource : IAudioSource
{
    private readonly IAudioSource source;
    private readonly uint targetSampleRate;

    private bool disposed;

    // The resampler that we reuse for sequential reads:
    private readonly WdlResampler _resampler;

    // Current frame positions:
    // - _currentFrameInResampledDomain is how many frames we've already *returned* to callers 
    //   in terms of the new sample rate domain.
    // - _currentFrameInSourceDomain is how many frames we've already consumed from _source 
    //   in terms of the original sample rate domain.
    private long _currentFrameInResampledDomain;
    private long _currentFrameInSourceDomain;

    // We store the ratio once, to avoid recomputing:
    private readonly double ratio; // ratio = source.SampleRate / targetSampleRate

    /// <summary>
    /// Creates a new <see cref="ResamplerAudioSource"/>.
    /// </summary>
    public ResamplerAudioSource(IAudioSource source, uint targetSampleRate)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        if (targetSampleRate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(targetSampleRate), "Must be > 0.");
        }

        this.targetSampleRate = targetSampleRate;
        _resampler = new WdlResampler();
        _resampler.SetFeedMode(false); // Request output frames and let WDL calculate the input required.

        // Precompute ratio for converting from new sample rate domain -> old domain
        //   new frames -> old frames
        // because outFrames * ratio = neededInFrames
        ratio = (double)this.source.SampleRate / this.targetSampleRate;

        // Let’s also set the resampler rates:
        _resampler.SetRates(this.source.SampleRate, this.targetSampleRate);

        // Optionally tweak resampler mode, filter, etc.
        // e.g.: _resampler.SetMode(true, 1, false);

        ResetResampler();
    }

    // IAudioSource boilerplate properties
    public TimeSpan Duration => source.Duration;
    public TimeSpan TotalDuration => source.TotalDuration;
    public uint SampleRate => targetSampleRate;
    public ushort ChannelCount => source.ChannelCount;
    public bool IsInitialized => source.IsInitialized;
    public ushort BitsPerSample => source.BitsPerSample;

    public long FramesCount => (long)Math.Floor(source.FramesCount / ratio);

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            source.Dispose();
        }
    }

    /// <summary>
    /// The main entry point that either continues sequential reading at the current position
    /// or, if <paramref name="startFrame"/> is not the next sequential frame,
    /// seeks (reinitializes the resampler) to random position.
    /// </summary>
    public async Task<Memory<float>> GetSamplesAsync(
        long startFrame,
        int maxFrames = int.MaxValue,
        CancellationToken cancellationToken = default
    )
    {
        if (disposed)
        {
            throw new ObjectDisposedException(nameof(ResamplerAudioSource));
        }

        // If startFrame differs from the next expected sequential position
        // then we are in a "random access" scenario => reset and seek.
        if (startFrame != _currentFrameInResampledDomain)
        {
            Seek(startFrame);
        }

        if (startFrame >= FramesCount || maxFrames <= 0)
        {
            return Memory<float>.Empty;
        }

        var availableFrames = FramesCount - startFrame;
        var framesToGenerate = (int)Math.Min(maxFrames, availableFrames);

        var output = new float[framesToGenerate * ChannelCount];
        var totalOutputProduced = 0;

        while (totalOutputProduced < framesToGenerate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var framesLeft = framesToGenerate - totalOutputProduced;
            var requested = _resampler.ResamplePrepare(framesLeft, ChannelCount, out _);
            var available = (int)Math.Min(requested, source.FramesCount - _currentFrameInSourceDomain);
            var input = available > 0
                ? await source.GetSamplesAsync(_currentFrameInSourceDomain, available, cancellationToken)
                : Memory<float>.Empty;

            // NAudio 3 exposes the input buffer as a span. Reacquire it after
            // awaiting the source, before consuming the prepared block.
            _resampler.ResamplePrepare(framesLeft, ChannelCount, out var inputBuffer);
            input.Span.CopyTo(inputBuffer);
            var inputFrames = input.Length / ChannelCount;
            _currentFrameInSourceDomain += inputFrames;
            var produced = _resampler.ResampleOut(
                output.AsSpan(totalOutputProduced * ChannelCount),
                inputFrames,
                framesLeft,
                ChannelCount);

            if (produced == 0 && inputFrames == 0)
            {
                break;
            }
            totalOutputProduced += produced;
        }

        // Now totalOutputProduced is how many frames we actually have
        _currentFrameInResampledDomain += totalOutputProduced;

        // If we generated fewer frames than requested, shrink the array
        if (totalOutputProduced < framesToGenerate)
        {
            var countFloats = totalOutputProduced * ChannelCount;
            var trimmed = new float[countFloats];
            Array.Copy(output, trimmed, countFloats);
            return trimmed;
        }

        return output;
    }

    public async Task<Memory<byte>> GetFramesAsync(
        long startFrame,
        int maxFrames = int.MaxValue,
        CancellationToken cancellationToken = default
    )
    {
        var floatSamples = await GetSamplesAsync(startFrame, maxFrames, cancellationToken);
        return SampleSerializer.Serialize(floatSamples, BitsPerSample);
    }

    public async Task<int> CopyFramesAsync(
        Memory<byte> destination,
        long startFrame,
        int maxFrames = int.MaxValue,
        CancellationToken cancellationToken = default
    )
    {
        var framesMemory = await GetFramesAsync(startFrame, maxFrames, cancellationToken);
        var framesSpan = framesMemory.Span;

        var bytesToCopy = Math.Min(destination.Length, framesSpan.Length);
        if (bytesToCopy > 0)
        {
            framesSpan.Slice(0, bytesToCopy).CopyTo(destination.Span);

            var bytesPerFrame = ChannelCount * (BitsPerSample / 8);
            return bytesToCopy / bytesPerFrame;
        }

        return 0;
    }

    /// <summary>
    /// Clear the internal state, reposition resampler, etc.
    /// </summary>
    private void ResetResampler()
    {
        _currentFrameInResampledDomain = 0;
        _currentFrameInSourceDomain = 0;
        _resampler.Reset();
    }

    /// <summary>
    /// Tells our class to reset the existing resampler and jump to a new position.
    /// Typically done when random-access reads detect a jump in `startFrame`.
    /// </summary>
    private void Seek(long newResampledFramePosition)
    {
        // Convert the new target position (resampled domain) to the source domain
        var newSourceFramePos = (long)Math.Floor(newResampledFramePosition * ratio);

        // We can simply reset the entire resampler state
        ResetResampler();

        // Advance our counters to reflect the new position
        _currentFrameInResampledDomain = newResampledFramePosition;
        _currentFrameInSourceDomain = newSourceFramePos;
    }
}
