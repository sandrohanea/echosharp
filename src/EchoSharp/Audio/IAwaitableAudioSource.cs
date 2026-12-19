// Licensed under the MIT license: https://opensource.org/licenses/MIT

namespace EchoSharp.Audio;

/// <summary>
/// Represents an audio source that can be awaited for new samples and can be flushed.
/// </summary>
public interface IAwaitableAudioSource : IAudioSource
{
    /// <summary>
    /// Waits for the source to be initialized.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="EndOfStreamException">The source was flushed before initialization.</exception>
    Task WaitForInitializationAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Waits for the source to exceed the given sample count or be flushed.
    /// </summary>
    /// <param name="sampleCount">The previous sample count.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task WaitForNewSamplesAsync(long sampleCount, CancellationToken cancellationToken);

    /// <summary>
    /// Waits for the source to exceed the given duration or be flushed.
    /// </summary>
    /// <param name="minimumDuration">The previous audio duration.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task WaitForNewSamplesAsync(TimeSpan minimumDuration, CancellationToken cancellationToken);

    /// <summary>
    /// Flushes the stream, indicating that no more data will be written.
    /// </summary>
    void Flush();

    bool IsFlushed { get; }
}
