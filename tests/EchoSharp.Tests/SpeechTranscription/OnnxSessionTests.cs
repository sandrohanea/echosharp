// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.Audio;
using EchoSharp.Onnx.SileroVad;
using EchoSharp.Onnx.Whisper;
using EchoSharp.SpeechTranscription;
using EchoSharp.VoiceActivityDetection;
using Microsoft.ML.OnnxRuntime;
using Xunit;

namespace EchoSharp.Tests.SpeechTranscription;

public class OnnxSessionTests
{
    private const string SileroPath = "./models/silero_vad.onnx";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Silero_ConfiguresEachSessionAndCanReuseDetectorAfterEarlyExit(bool fromMemory)
    {
        var token = TestContext.Current.CancellationToken;
        var options = fromMemory
            ? new SileroVadOptions(await File.ReadAllBytesAsync(SileroPath, token))
            : new SileroVadOptions(SileroPath);
        var sessions = new List<SessionOptions>();
        options.ConfigureSessionOptions = session =>
        {
            Assert.Equal(1, session.IntraOpNumThreads);
            Assert.Equal(1, session.InterOpNumThreads);
            session.AppendExecutionProvider_CPU();
            sessions.Add(session);
        };
        var factory = new SileroVadDetectorFactory(options);
        using var source = new WaveFileAudioSource("./files/testFile.wav", aggregationStrategy: DefaultChannelAggregationStrategies.Average);
        await source.InitializeAsync(token);

        for (var i = 0; i < 2; i++)
        {
            using var detector = factory.CreateVadDetector(new VadDetectorOptions());
            Assert.Equal(i + 1, sessions.Count);
            Assert.True(sessions[i].IsClosed);

            VadSegment first;
            await using (var iterator = detector.DetectSegmentsAsync(source, token).GetAsyncEnumerator(token))
            {
                Assert.True(await iterator.MoveNextAsync());
                first = iterator.Current;
            }

            var segments = new List<VadSegment>();
            await foreach (var segment in detector.DetectSegmentsAsync(source, token))
            {
                segments.Add(segment);
            }
            Assert.NotEmpty(segments);
            Assert.Equal(first.StartTime, segments[0].StartTime);
            Assert.Equal(first.Duration, segments[0].Duration);
        }
        Assert.NotSame(sessions[0], sessions[1]);
    }

    [Fact]
    public async Task Silero_ObservesCancellationEvenWhenThereIsNoSpeech()
    {
        var token = TestContext.Current.CancellationToken;
        using var detector = new SileroVadDetectorFactory(new SileroVadOptions(SileroPath))
            .CreateVadDetector(new VadDetectorOptions());
        using var source = new SilenceAudioSource(TimeSpan.FromSeconds(1), 16000);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await using var iterator = detector.DetectSegmentsAsync(source, cancellation.Token).GetAsyncEnumerator(token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => iterator.MoveNextAsync().AsTask());

        await using var retry = detector.DetectSegmentsAsync(source, token).GetAsyncEnumerator(token);
        Assert.False(await retry.MoveNextAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whisper_DisposesOptionsWhenProviderConfigurationFails(bool fromMemory)
    {
        SessionOptions? captured = null;
        void Configure(SessionOptions session)
        {
            captured = session;
            throw new InvalidOperationException("Provider unavailable");
        }

        using var factory = fromMemory
            ? new WhisperOnnxSpeechTranscriptorFactory(Array.Empty<byte>()) { ConfigureSessionOptions = Configure }
            : new WhisperOnnxSpeechTranscriptorFactory("unused.onnx") { ConfigureSessionOptions = Configure };
        var error = Assert.Throws<InvalidOperationException>(() => factory.Create(new SpeechTranscriptorOptions()));
        Assert.Equal("Provider unavailable", error.Message);
        Assert.NotNull(captured);
        Assert.True(captured.IsClosed);
    }
}
