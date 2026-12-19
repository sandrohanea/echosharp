// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.NAudio;
using NAudio.Wave;
using NSubstitute;
using Xunit;

namespace EchoSharp.Tests.Audio;

public class MicrophoneInputSourceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecordingStoppedFlushesAndPreservesDeviceError(bool failed)
    {
        var device = Substitute.For<IWaveIn>();
        device.WaveFormat.Returns(new WaveFormat(16000, 16, 1));
        using var source = new MicrophoneInputSource(device, true, false, 16, 16, null);
        var pending = source.WaitForNewSamplesAsync(0, default);
        var error = failed ? new IOException("Device lost.") : null;

        device.RecordingStopped += Raise.Event<EventHandler<StoppedEventArgs>>(device, new StoppedEventArgs(error));

        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(source.IsFlushed);
        Assert.Same(error, source.RecordingException);
    }
}
