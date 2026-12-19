// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.Onnx.Sherpa.SpeechTranscription;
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

    private static SherpaOnnxSpeechTranscriptorFactory CreateFactory(OnlineModelConfig model)
        => new(new SherpaOnnxOnlineTranscriptorOptions { OnlineModelConfig = model });
}
