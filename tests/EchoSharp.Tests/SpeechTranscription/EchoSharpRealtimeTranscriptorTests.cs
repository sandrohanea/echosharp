// Licensed under the MIT license: https://opensource.org/licenses/MIT

using System.Globalization;
using System.Runtime.InteropServices;
using EchoSharp.Audio;
using EchoSharp.SpeechTranscription;
using Xunit;
using EchoSharp.Whisper.net;
using EchoSharp.WebRtc.WebRtcVadSharp;
using EchoSharp.Onnx.SileroVad;
using SherpaOnnx;
using EchoSharp.Onnx.Sherpa.SpeechTranscription;
using EchoSharp.VoiceActivityDetection;
using EchoSharp.Whisper.net.SileroVad;

namespace EchoSharp.Tests.SpeechTranscription;

public class EchoSharpRealtimeTranscriptorTests
{
    [Theory]
    [InlineData("webrtc", "whisper")]
    [InlineData("silero", "whisper")]
    [InlineData("whisper-silero", "whisper")]
    [InlineData("webrtc", "sherpa")]
    [InlineData("silero", "sherpa")]
    [InlineData("whisper-silero", "sherpa")]
    public async Task RealTime_Integration_Test(string vadDetector, string transcriptor)
    {
        // webrtc component is not available on non-windows devices
        if (vadDetector == "webrtc" && !RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        IVadDetectorFactory vadDetectorFactory = vadDetector == "webrtc"
            ? new WebRtcVadSharpDetectorFactory(new WebRtcVadSharpOptions())
            : vadDetector == "silero"
            ? new SileroVadDetectorFactory(new SileroVadOptions("./models/silero_vad.onnx")
            {
                Threshold = 0.2f,
                ThresholdGap = 0.05f
            })
            : new WhisperSileroVadDetectorFactory(new WhisperSileroVadOptions("./models/ggml-silero-v6.2.0.bin")
            {
                Threshold = 0.2f
            });

        var modelConfig = new OnlineModelConfig();
        var ctcFstDecoderConfig = new OnlineCtcFstDecoderConfig();

        modelConfig.Zipformer2Ctc.Model = "./models/sherpa-onnx-streaming-zipformer-ctc-small-2024-03-18/ctc-epoch-30-avg-3-chunk-16-left-128.int8.onnx";

        modelConfig.Tokens = "./models/sherpa-onnx-streaming-zipformer-ctc-small-2024-03-18/tokens.txt";
        modelConfig.Provider = "cpu";
        modelConfig.NumThreads = 1;
        modelConfig.Debug = 0;
        ctcFstDecoderConfig.Graph = "./models/sherpa-onnx-streaming-zipformer-ctc-small-2024-03-18/HLG.fst";

        using ISpeechTranscriptorFactory transcriptorFactory = transcriptor == "whisper"
            ? new WhisperSpeechTranscriptorFactory("./models/ggml-base.bin")
            : new SherpaOnnxSpeechTranscriptorFactory(new SherpaOnnxOnlineTranscriptorOptions()
            {
                OnlineModelConfig = modelConfig,
                OnlineCtcFstDecoderConfig = ctcFstDecoderConfig
            });

        var vadDetectorOptions = new VadDetectorOptions
        {
            MinSpeechDuration = TimeSpan.FromMilliseconds(50),
            MinSilenceDuration = TimeSpan.FromMilliseconds(50)
        };

        var realTimeTranscriptorFactory = new EchoSharpRealtimeTranscriptorFactory(
            transcriptorFactory,
            vadDetectorFactory,
            vadDetectorOptions: vadDetectorOptions);

        var realTimeTranscriptor = realTimeTranscriptorFactory.Create(new RealtimeSpeechTranscriptorOptions()
        {
            LanguageAutoDetect = true,
            AutodetectLanguageOnce = true,
            Language = new CultureInfo("en-US"),
            IncludeSpeechRecogizingEvents = true,
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var audio = await File.ReadAllBytesAsync("./files/testFile.wav", timeout.Token);
        using var source = new StreamingWaveSource(audio);
        source.FeedNextChunk();

        var events = new List<IRealtimeRecognitionEvent>();
        await foreach (var item in realTimeTranscriptor.TranscribeAsync(source, timeout.Token))
        {
            events.Add(item);
            if (item is RealtimeSegmentRecognizing && !source.IsFlushed)
            {
                // A partial has been observed. Drain the recording without repeatedly
                // transcribing every prefix of the same utterance.
                source.FeedRemainderAndFlush();
            }
        }

        Assert.IsType<RealtimeSessionStarted>(events.First());
        Assert.Contains(events, item => item is RealtimeSegmentRecognizing);
        Assert.Contains(events, item => item is RealtimeSegmentRecognized);
        Assert.IsType<RealtimeSessionStopped>(events.Last());
    }

    // Advance the WAV only when the transcriptor has finished processing the
    // previous chunk. Even a slow first inference sees the same audio boundaries.
    private sealed class StreamingWaveSource(ReadOnlyMemory<byte> remaining)
        : AwaitableWaveFileSource(aggregationStrategy: DefaultChannelAggregationStrategies.Average), IAwaitableAudioSource
    {
        public void FeedNextChunk()
        {
            if (remaining.IsEmpty)
            {
                Flush();
                return;
            }

            var size = Math.Min(9600, remaining.Length); // 300 ms of mono 16 kHz PCM16
            WriteData(remaining[..size]);
            remaining = remaining[size..];
        }

        public void FeedRemainderAndFlush()
        {
            WriteData(remaining);
            remaining = default;
            Flush();
        }

        Task IAwaitableAudioSource.WaitForNewSamplesAsync(TimeSpan minimumDuration, CancellationToken cancellationToken)
        {
            while (!IsFlushed && Duration <= minimumDuration)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FeedNextChunk();
            }
            return Task.CompletedTask;
        }
    }
}
