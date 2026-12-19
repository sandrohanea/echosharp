// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.Audio;
using Xunit;

namespace EchoSharp.Tests.Audio;

public class AwaitableAudioSourceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task InitializeAndDirectWritesNotifyPendingReaders()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = new AwaitableAudioSource();
        var initialized = source.WaitForInitializationAsync(token);
        source.Initialize(new AudioSourceHeader { Channels = 1, SampleRate = 16000, BitsPerSample = 16 });
        await initialized.WaitAsync(Timeout, token);

        var firstFrame = source.WaitForNewSamplesAsync(0, token);
        source.AddFrame(new float[] { 0.5f });
        await firstFrame.WaitAsync(Timeout, token);

        var nextFrame = source.WaitForNewSamplesAsync(source.Duration, token);
        source.AddFrame(new byte[] { 0, 0 });
        await nextFrame.WaitAsync(Timeout, token);
        Assert.Equal(2, source.FramesCount);
    }

    [Fact]
    public async Task CancelledReaderDoesNotConsumeFlush()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = new AwaitableAudioSource();
        source.Initialize(new AudioSourceHeader { Channels = 1, SampleRate = 16000, BitsPerSample = 16 });
        using var cancellation = new CancellationTokenSource();
        var reading = source.WaitForNewSamplesAsync(0, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading.WaitAsync(Timeout, token));

        var next = source.WaitForNewSamplesAsync(0, token);
        source.Flush();
        await next.WaitAsync(Timeout, token);
        Assert.Throws<InvalidOperationException>(() => source.AddFrame(new float[] { 1 }));
    }

    [Fact]
    public async Task FlushBeforeInitializationEndsPendingRead()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = new AwaitableWaveFileSource();
        var initialized = source.WaitForInitializationAsync(token);
        source.Flush();
        await Assert.ThrowsAsync<EndOfStreamException>(() => initialized.WaitAsync(Timeout, token));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(43)]
    public async Task WaveHeaderEndingOnChunkBoundaryDoesNotBecomeAudio(int split)
    {
        using var source = new AwaitableWaveFileSource();
        var header = Convert.FromHexString("524946462600000057415645666D74201000000001000100803E0000007D0000020010006461746102000000");
        if (split > 0)
        {
            source.WriteData(header.AsMemory(0, split));
        }
        source.WriteData(header.AsMemory(split));
        Assert.True(source.IsInitialized);
        Assert.Equal(0, source.FramesCount);
        source.WriteData(new byte[] { 0, 64 });
        var samples = await source.GetSamplesAsync(0, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new float[] { 0.5f }, samples.ToArray());
    }

    [Fact]
    public async Task FragmentedStereoInputIsCopiedAndAggregatedBeforeStorage()
    {
        using var source = new AwaitableWaveFileSource(aggregationStrategy: DefaultChannelAggregationStrategies.Average);
        source.Initialize(new AudioSourceHeader { Channels = 2, SampleRate = 16000, BitsPerSample = 16 });

        byte[] reusableBuffer = [0, 64];
        source.WriteData(reusableBuffer);
        Assert.Equal(0, source.FramesCount);
        reusableBuffer[1] = 0;
        source.WriteData(reusableBuffer);
        var samples = await source.GetSamplesAsync(0, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new float[] { 0.25f }, samples.ToArray());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 5)]
    public async Task BufferGrowthReservesACompleteFrame(int floats, int bytes)
    {
        using var source = new BufferedMemoryAudioSource(true, true, floats, bytes);
        source.Initialize(new AudioSourceHeader { Channels = 2, SampleRate = 16000, BitsPerSample = 16 });
        source.AddFrame(new byte[] { 0, 64, 0, 0 });
        source.AddFrame(new float[] { 0, -0.5f });
        var token = TestContext.Current.CancellationToken;
        var samples = await source.GetSamplesAsync(0, cancellationToken: token);
        var frames = await source.GetFramesAsync(0, cancellationToken: token);
        Assert.Equal(new float[] { 0.5f, 0, 0, -0.5f }, samples.ToArray());
        Assert.Equal(8, frames.Length);
    }
}
