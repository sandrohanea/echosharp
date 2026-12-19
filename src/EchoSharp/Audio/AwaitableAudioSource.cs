// Licensed under the MIT license: https://opensource.org/licenses/MIT

namespace EchoSharp.Audio;

/// <summary>
/// Represents an audio source that can be awaited for audio data.
/// </summary>
/// <remarks>
/// Important: This should be used at most by one writer and one reader.
/// It can store samples as floats or as bytes, or both. By default, it stores samples as floats.
/// Based on your usage, you can choose to store samples as bytes, floats, or both.
/// If storing them as floats, they will be deserialized from bytes when they are added and returned directly when requested.
/// If storing them as bytes, they will be serialized from floats when they are added and returned directly when requested.
/// If you want to optimize your memory usage, you can store them in the same format as they are added.
/// If you want to optimize your CPU usage, you can store them in the format you want to use them in.
/// </remarks>
public class AwaitableAudioSource(bool storeSamples = true,
                                  bool storeBytes = false,
                                  int initialSizeFloats = BufferedMemoryAudioSource.DefaultInitialSize,
                                  int initialSizeBytes = BufferedMemoryAudioSource.DefaultInitialSize,
                                  IChannelAggregationStrategy? aggregationStrategy = null)
    : DiscardableMemoryAudioSource(storeSamples, storeBytes, initialSizeFloats, initialSizeBytes, aggregationStrategy), IAwaitableAudioSource
{
#if NET9_0_OR_GREATER
    protected readonly Lock syncRoot = new();
#else
    protected readonly object syncRoot = new();
#endif
    private TaskCompletionSource? sourceChanged;
    private volatile bool isFlushed;

    /// <summary>
    /// Gets a value indicating whether the source is flushed.
    /// </summary>
    public bool IsFlushed => isFlushed;

    public override void Initialize(AudioSourceHeader header)
    {
        lock (syncRoot)
        {
            if (IsFlushed)
            {
                throw new InvalidOperationException("Cannot initialize a flushed source.");
            }
            base.Initialize(header);
            SignalChange();
        }
    }

    public override Task<Memory<byte>> GetFramesAsync(long startFrame, int maxFrames = int.MaxValue, CancellationToken cancellationToken = default)
    {
        lock (syncRoot)
        {
            // Calling the base method with lock is fine here, as the base method will not await anything.
            return base.GetFramesAsync(startFrame, maxFrames, cancellationToken);
        }
    }

    public override Task<int> CopyFramesAsync(Memory<byte> destination, long startFrame, int maxFrames = int.MaxValue, CancellationToken cancellationToken = default)
    {
        lock (syncRoot)
        {
            // Calling the base method with lock is fine here, as the base method will not await anything.
            return base.CopyFramesAsync(destination, startFrame, maxFrames, cancellationToken);
        }
    }

    public override Task<Memory<float>> GetSamplesAsync(long startFrame, int maxFrames = int.MaxValue, CancellationToken cancellationToken = default)
    {
        lock (syncRoot)
        {
            // Calling the base method with lock is fine here, as the base method will not await anything.
            return base.GetSamplesAsync(startFrame, maxFrames, cancellationToken);
        }
    }

    public override void DiscardFrames(int count)
    {
        lock (syncRoot)
        {
            base.DiscardFrames(count);
        }
    }

    public override void AddFrame(ReadOnlyMemory<byte> frame)
    {
        lock (syncRoot)
        {
            if (IsFlushed)
            {
                throw new InvalidOperationException("The source is flushed and cannot accept new frames.");
            }
            base.AddFrame(frame);
            SignalChange();
        }
    }

    public override void AddFrame(ReadOnlyMemory<float> frame)
    {
        lock (syncRoot)
        {
            if (IsFlushed)
            {
                throw new InvalidOperationException("The source is flushed and cannot accept new frames.");
            }
            base.AddFrame(frame);
            SignalChange();
        }
    }

    /// <inheritdoc/>
    public Task WaitForNewSamplesAsync(long sampleCount, CancellationToken cancellationToken)
        => WaitUntilAsync(() => SampleVirtualCount > sampleCount, cancellationToken);

    /// <inheritdoc/>
    public Task WaitForNewSamplesAsync(TimeSpan minimumDuration, CancellationToken cancellationToken)
        => WaitUntilAsync(() => IsInitialized && Duration > minimumDuration, cancellationToken);

    /// <inheritdoc/>
    public async Task WaitForInitializationAsync(CancellationToken cancellationToken)
    {
        await WaitUntilAsync(() => IsInitialized, cancellationToken).ConfigureAwait(false);
        if (!IsInitialized)
        {
            throw new EndOfStreamException("The audio source was flushed before initialization.");
        }
    }

    private async Task WaitUntilAsync(Func<bool> ready, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task change;
            lock (syncRoot)
            {
                // Register under the same lock as the check so a write or flush cannot be missed.
                if (IsFlushed || ready())
                {
                    return;
                }
                sourceChanged ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                change = sourceChanged.Task;
            }
            await change.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Flush()
    {
        lock (syncRoot)
        {
            isFlushed = true;
            SignalChange();
        }
    }

    /// <summary>
    /// Notifies that new samples are available.
    /// </summary>
    public void NotifyNewSamples()
    {
        lock (syncRoot)
        {
            SignalChange();
        }
    }

    private void SignalChange()
    {
        sourceChanged?.TrySetResult();
        sourceChanged = null;
    }
}
