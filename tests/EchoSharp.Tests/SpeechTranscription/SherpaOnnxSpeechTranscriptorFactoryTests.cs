// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.Audio;
using EchoSharp.Onnx.Sherpa.SpeechTranscription;
using EchoSharp.SpeechTranscription;
using SherpaOnnx;
using Xunit;

namespace EchoSharp.Tests.SpeechTranscription;

public class SherpaOnnxSpeechTranscriptorFactoryTests
{
    [Fact]
    public void OnlineModel_RejectsMixedNemoCtcAndTransducer()
    {
        var model = new OnlineModelConfig();
        model.NemoCtc.Model = "nemo128.onnx";
        model.Transducer.Encoder = "encoder-model.onnx";
        model.Transducer.Decoder = "decoder_joint-model.int8.onnx";

        var exception = Assert.Throws<ArgumentException>(() => CreateFactory(model));

        Assert.Contains("NemoCtc", exception.Message);
        Assert.Contains("Transducer", exception.Message);
    }

    [Theory]
    [InlineData("", "decoder.onnx", "joiner.onnx")]
    [InlineData("encoder.onnx", " ", "joiner.onnx")]
    [InlineData("encoder.onnx", "decoder.onnx", "")]
    [InlineData("", "", "joiner.onnx")]
    public void OnlineModel_RejectsIncompleteTransducer(string encoder, string decoder, string joiner)
    {
        var model = new OnlineModelConfig();
        model.Transducer.Encoder = encoder;
        model.Transducer.Decoder = decoder;
        model.Transducer.Joiner = joiner;

        var exception = Assert.Throws<ArgumentException>(() => CreateFactory(model));

        Assert.Contains("Encoder, Decoder and Joiner", exception.Message);
    }

    [Fact]
    public void OnlineModel_AcceptsSeparateCtcAndTransducerConfigurations()
    {
        var ctc = new OnlineModelConfig { Tokens = "tokens.txt" };
        ctc.NemoCtc.Model = "ctc.onnx";
        using var ctcFactory = CreateFactory(ctc);

        var transducer = new OnlineModelConfig { Tokens = "tokens.txt" };
        transducer.Transducer.Encoder = "encoder.onnx";
        transducer.Transducer.Decoder = "decoder.onnx";
        transducer.Transducer.Joiner = "joiner.onnx";
        using var transducerFactory = CreateFactory(transducer);
    }

    [Fact]
    public async Task OfflineParakeet_TranscribesTheEntireUtteranceWithTrailingSilence()
    {
        var dir = Environment.GetEnvironmentVariable("ECHOSHARP_PARAKEET_MODEL_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(dir), "Set ECHOSHARP_PARAKEET_MODEL_DIR to the extracted Parakeet TDT v3 int8 model.");

        var model = new OfflineModelConfig();
        model.Transducer.Encoder = Path.Combine(dir, "encoder.int8.onnx");
        model.Transducer.Decoder = Path.Combine(dir, "decoder.int8.onnx");
        model.Transducer.Joiner = Path.Combine(dir, "joiner.int8.onnx");
        model.Tokens = Path.Combine(dir, "tokens.txt");
        model.ModelType = "nemo_transducer";

        using var factory = new SherpaOnnxSpeechTranscriptorFactory(
            new SherpaOnnxOfflineTranscriptorOptions { OfflineModelConfig = model });
        using var transcriptor = factory.Create(new SpeechTranscriptorOptions());
        using var source = new WaveFileAudioSource(Path.Combine(dir, "test_wavs", "en.wav"));
        var token = TestContext.Current.CancellationToken;
        await source.InitializeAsync(token);

        var segments = new List<TranscriptSegment>();
        await foreach (var segment in transcriptor.TranscribeAsync(source, token))
        {
            segments.Add(segment);
        }

        var result = Assert.Single(segments);
        Assert.Contains("what you can do for your country", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(source.Duration, result.StartTime + result.Duration);
    }

    private static SherpaOnnxSpeechTranscriptorFactory CreateFactory(OnlineModelConfig model)
        => new(new SherpaOnnxOnlineTranscriptorOptions { OnlineModelConfig = model });
}
