// Licensed under the MIT license: https://opensource.org/licenses/MIT

using System.Runtime.InteropServices;
using EchoSharp.Audio;
using EchoSharp.NAudio;
using NLayer.NAudioSupport;
using Xunit;

namespace EchoSharp.Tests.Audio;

public class Mp3AudioSourceTests
{
    private const string FileName = "./files/testFile.mp3";

    [Fact]
    public async Task StereoReadsPreserveBothChannelsAndSeekToTheRequestedFrame()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var source = new Mp3AudioSource(FileName);
        Assert.Equal(2, source.ChannelCount);
        Assert.Equal(16, source.BitsPerSample);
        Assert.Equal(44100u, source.SampleRate);

        const int frameCount = 32768;
        var samples = (await source.GetSamplesAsync(0, frameCount, cancellationToken)).ToArray();
        Assert.Equal(frameCount * 2, samples.Length);

        // Compare the PCM16 conversion with the decoder's original IEEE floats.
        using var decoder = new ManagedMpegStream(FileName);
        var bytes = new byte[samples.Length * sizeof(float)];
        await decoder.ReadExactlyAsync(bytes, cancellationToken);
        var expected = MemoryMarshal.Cast<byte, float>(bytes).ToArray();
        Assert.InRange(samples.Max(Math.Abs), 0.1f, 1f);
        Assert.InRange(samples.Zip(expected, (x, y) => Math.Abs(x - y)).Max(), 0, 0.00005f);

        const int startFrame = 22050;
        var block = await source.GetSamplesAsync(startFrame, 4096, cancellationToken);
        Assert.Equal(samples.AsSpan(startFrame * 2, 4096 * 2), block.Span);

        var pastEnd = await source.GetSamplesAsync(source.FramesCount + 1, 1, cancellationToken);
        Assert.True(pastEnd.IsEmpty);
    }

    [Fact]
    public async Task ResamplingToMonoInTwoBlocksMatchesOneRead()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var source = new ResamplerAudioSource(
            new Mp3AudioSource(FileName, aggregationStrategy: DefaultChannelAggregationStrategies.Average), 16000);

        var first = await source.GetSamplesAsync(0, 4096, cancellationToken);
        var second = await source.GetSamplesAsync(4096, 4096, cancellationToken);
        var whole = await source.GetSamplesAsync(0, 8192, cancellationToken);

        Assert.Equal(4096, first.Length);
        Assert.Equal(4096, second.Length);
        Assert.Equal(8192, whole.Length);
        Assert.InRange(whole.ToArray().Max(Math.Abs), 0.1f, 1f);
        var combined = first.ToArray().Concat(second.ToArray());
        Assert.InRange(combined.Zip(whole.ToArray(), (x, y) => Math.Abs(x - y)).Max(), 0, 0.00001f);
    }
}
