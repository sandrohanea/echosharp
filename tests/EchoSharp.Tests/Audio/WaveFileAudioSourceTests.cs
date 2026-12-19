// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.Audio;
using Xunit;

namespace EchoSharp.Tests.Audio;

public class WaveFileAudioSourceTests
{
    [Fact]
    public async Task GetSamplesAsync_SkipsTheEntireWaveHeader()
    {
        // Standard 44-byte PCM16 header followed by one sample at half amplitude.
        var wave = Convert.FromHexString("524946462600000057415645666D74201000000001000100803E0000007D00000200100064617461020000000040");
        using var stream = new MemoryStream(wave);
        using var source = new WaveFileAudioSource(stream);
        var token = TestContext.Current.CancellationToken;
        await source.InitializeAsync(token);

        var samples = await source.GetSamplesAsync(0, cancellationToken: token);

        Assert.Equal(1, source.FramesCount);
        Assert.Equal(new float[] { 0.5f }, samples.ToArray());
    }
}
