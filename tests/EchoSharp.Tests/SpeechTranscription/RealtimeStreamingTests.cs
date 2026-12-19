// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.Audio;
using EchoSharp.SpeechTranscription;
using EchoSharp.VoiceActivityDetection;
using NSubstitute;
using Xunit;

namespace EchoSharp.Tests.SpeechTranscription;

public class RealtimeStreamingTests
{
    [Fact]
    public async Task ProcessingIntervalThrottlesPartialResultsButNotFinals()
    {
        using var source = CreateSource();
        source.WriteData(new byte[6400]); // 200 ms
        var detector = Substitute.For<IVadDetector>();
        var calls = 0;

        async IAsyncEnumerable<VadSegment> Detect(IAudioSource slice)
        {
            await Task.CompletedTask;
            calls++;
            if (calls < 3)
            {
                source.WriteData(new byte[320]); // Another 10 ms during processing
            }
            else
            {
                source.Flush();
            }
            yield return new VadSegment { Duration = slice.Duration, IsIncomplete = calls < 3 };
        }

        detector.DetectSegmentsAsync(Arg.Any<IAudioSource>(), Arg.Any<CancellationToken>())
            .Returns(call => Detect(call.Arg<IAudioSource>()));
        var transcriptor = CreateTranscriptor(detector, new EchoSharpRealtimeOptions
        {
            ProcessingInterval = TimeSpan.FromMilliseconds(100),
            MinTranscriptDuration = TimeSpan.Zero
        });
        var events = await CollectAsync(transcriptor, source);
        Assert.Collection(events,
            e => Assert.IsType<RealtimeSessionStarted>(e),
            e => Assert.IsType<RealtimeSegmentRecognizing>(e),
            e => Assert.IsType<RealtimeSegmentRecognized>(e),
            e => Assert.IsType<RealtimeSessionStopped>(e));
        Assert.Equal(3, calls);
        Assert.Equal(0, source.FramesCount);
        detector.Received(1).Dispose();
    }

    [Fact]
    public async Task RepeatedSilenceDiscardsStayAlignedWithTheNextSlice()
    {
        using var source = CreateSource();
        var detector = Substitute.For<IVadDetector>();
        var calls = 0;
        var silence = new byte[640]; // 20 ms
        source.WriteData(silence);

        async IAsyncEnumerable<VadSegment> Detect(IAudioSource slice)
        {
            var samples = await slice.GetSamplesAsync(0, cancellationToken: TestContext.Current.CancellationToken);
            Assert.InRange(samples.Length, 320, 400);
            Assert.Equal(samples.Length, source.FramesCount);
            if (++calls < 500)
            {
                source.WriteData(silence);
            }
            else
            {
                source.Flush();
            }
            yield break;
        }

        detector.DetectSegmentsAsync(Arg.Any<IAudioSource>(), Arg.Any<CancellationToken>())
            .Returns(call => Detect(call.Arg<IAudioSource>()));
        var transcriptor = CreateTranscriptor(detector, new EchoSharpRealtimeOptions { SilenceDiscardInterval = TimeSpan.FromMilliseconds(10) });
        var events = await CollectAsync(transcriptor, source);
        Assert.Equal(2, events.Count);
        Assert.Equal(500, calls);
        Assert.Equal(80, source.FramesCount);
        Assert.Equal(160000, source.SampleVirtualCount);
    }

    [Fact]
    public async Task CancellingIdleTranscriptionDisposesDetector()
    {
        using var source = CreateSource();
        var token = TestContext.Current.CancellationToken;
        using var cancellation = new CancellationTokenSource();
        var detector = Substitute.For<IVadDetector>();
        var transcriptor = CreateTranscriptor(detector, new EchoSharpRealtimeOptions());
        await using var iterator = transcriptor.TranscribeAsync(source, cancellation.Token).GetAsyncEnumerator(token);
        Assert.True(await iterator.MoveNextAsync());
        var next = iterator.MoveNextAsync().AsTask();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.WaitAsync(TimeSpan.FromSeconds(5), token));
        detector.Received(1).Dispose();
    }

    private static AwaitableWaveFileSource CreateSource()
    {
        var source = new AwaitableWaveFileSource();
        source.Initialize(new AudioSourceHeader { Channels = 1, SampleRate = 16000, BitsPerSample = 16 });
        return source;
    }

    private static IRealtimeSpeechTranscriptor CreateTranscriptor(IVadDetector detector, EchoSharpRealtimeOptions options)
    {
        var vadFactory = Substitute.For<IVadDetectorFactory>();
        vadFactory.CreateVadDetector(Arg.Any<VadDetectorOptions>()).Returns(detector);
        var speechFactory = Substitute.For<ISpeechTranscriptorFactory>();
        var speech = Substitute.For<ISpeechTranscriptor>();
        speechFactory.Create(Arg.Any<SpeechTranscriptorOptions>()).Returns(speech);
        speech.TranscribeAsync(Arg.Any<IAudioSource>(), Arg.Any<CancellationToken>()).Returns(_ => Transcribe());
        return new EchoSharpRealtimeTranscriptorFactory(speechFactory, vadFactory, echoSharpOptions: options)
            .Create(new RealtimeSpeechTranscriptorOptions { IncludeSpeechRecogizingEvents = true });
    }

    private static async IAsyncEnumerable<TranscriptSegment> Transcribe()
    {
        await Task.CompletedTask;
        yield return new TranscriptSegment { Text = "speech" };
    }

    private static async Task<List<IRealtimeRecognitionEvent>> CollectAsync(IRealtimeSpeechTranscriptor transcriptor, IAwaitableAudioSource source)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var events = new List<IRealtimeRecognitionEvent>();
        await foreach (var item in transcriptor.TranscribeAsync(source, timeout.Token))
        {
            events.Add(item);
        }
        return events;
    }
}
