// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.NAudio;
using NAudio.Wave;
using NSubstitute;
using Xunit;

namespace EchoSharp.Tests.Audio;

public class MicrophoneInputSourceTests
{
    [Fact]
    public async Task DataAvailableUsesOnlyTheRecordedBytes()
    {
        var device = Substitute.For<IWaveIn>();
        device.WaveFormat.Returns(new WaveFormat(16000, 16, 1));
        using var source = new MicrophoneInputSource(device, true, false, 16, 16, null);

        var data = new WaveInEventArgs([0, 64, 0, 32], 2);
        device.DataAvailable += Raise.Event<EventHandler<WaveInEventArgs>>(device, data);

        var samples = await source.GetSamplesAsync(0, 1, TestContext.Current.CancellationToken);
        Assert.Equal(1, source.FramesCount);
        Assert.Equal(0.5f, samples.Span[0], 4);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecordingStoppedFlushesAndPreservesDeviceError(bool failed)
    {
        var device = Substitute.For<IWaveIn>();
        device.WaveFormat.Returns(new WaveFormat(16000, 16, 1));
        using var source = new MicrophoneInputSource(device, true, false, 16, 16, null);
        var pending = source.WaitForNewSamplesAsync(0, TestContext.Current.CancellationToken);
        var error = failed ? new IOException("Device lost.") : null;

        device.RecordingStopped += Raise.Event<EventHandler<StoppedEventArgs>>(device, new StoppedEventArgs(error));

        await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(source.IsFlushed);
        Assert.Same(error, source.RecordingException);
    }
}
