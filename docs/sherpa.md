# Using Sherpa models with EchoSharp

Each example is a standalone .NET console program with implicit usings enabled. Reference `EchoSharp.Onnx.Sherpa`, extract the indicated archive under `models/`, and run the program from the directory containing `models/`.

## Choose one model family

Use the configuration that matches the model’s export. For example, an online NeMo CTC model takes a single graph in `OnlineModelConfig.NemoCtc.Model`. An online transducer takes three separate graphs in `Transducer.Encoder`, `Transducer.Decoder` and `Transducer.Joiner`. Use the token table from the same model package. A combined `decoder_joint` graph cannot fill the two separate decoder and joiner fields.

EchoSharp checks for mixed online NeMo CTC and transducer settings and missing transducer paths when you create the factory. These checks do not verify the files or their compatibility. Consult the [Sherpa model guide](https://k2-fsa.github.io/sherpa/onnx/c-api/html/offline_asr.html) for the fields required by each offline model.

## Transcribe a file with Parakeet TDT

Download the [Parakeet TDT v3 int8 archive](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2). This export is an **offline** NeMo transducer. Use the included English WAV file to check your setup. For your own recordings, the model authors recommend 16 kHz mono audio split at pauses.

```csharp
using EchoSharp.Audio;
using EchoSharp.Onnx.Sherpa.SpeechTranscription;
using EchoSharp.SpeechTranscription;
using SherpaOnnx;

const string dir = "models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8";
var model = new OfflineModelConfig();
model.Transducer.Encoder = $"{dir}/encoder.int8.onnx";
model.Transducer.Decoder = $"{dir}/decoder.int8.onnx";
model.Transducer.Joiner = $"{dir}/joiner.int8.onnx";
model.Tokens = $"{dir}/tokens.txt";
model.ModelType = "nemo_transducer";

using var factory = new SherpaOnnxSpeechTranscriptorFactory(
    new SherpaOnnxOfflineTranscriptorOptions { OfflineModelConfig = model });
using var transcriptor = factory.Create(new SpeechTranscriptorOptions());
using var source = new WaveFileAudioSource($"{dir}/test_wavs/en.wav");
await source.InitializeAsync();
await foreach (var segment in transcriptor.TranscribeAsync(source, CancellationToken.None))
{
    Console.WriteLine(segment.Text);
}
```

For live capture, pass the offline factory to `EchoSharpRealtimeTranscriptorFactory` with a voice activity detector. EchoSharp sends the resulting speech segments to the offline recognizer.

## Spot keywords with Sherpa

Download the [GigaSpeech keyword spotting archive](https://github.com/k2-fsa/sherpa-onnx/releases/download/kws-models/sherpa-onnx-kws-zipformer-gigaspeech-3.3M-2024-01-01.tar.bz2). EchoSharp reads the audio. The `SherpaOnnx.KeywordSpotter` API from the transitive `org.k2fsa.sherpa.onnx` package handles keyword detection separately from EchoSharp transcription events.

```csharp
using EchoSharp.Audio;
using SherpaOnnx;

const string dir = "models/sherpa-onnx-kws-zipformer-gigaspeech-3.3M-2024-01-01";
const string suffix = "epoch-12-avg-2-chunk-16-left-64.int8.onnx";
var config = new KeywordSpotterConfig();
config.ModelConfig.Transducer.Encoder = $"{dir}/encoder-{suffix}";
config.ModelConfig.Transducer.Decoder = $"{dir}/decoder-{suffix}";
config.ModelConfig.Transducer.Joiner = $"{dir}/joiner-{suffix}";
config.ModelConfig.Tokens = $"{dir}/tokens.txt";
config.KeywordsFile = $"{dir}/test_wavs/test_keywords.txt";

using var source = new WaveFileAudioSource($"{dir}/test_wavs/0.wav");
await source.InitializeAsync();
using var spotter = new KeywordSpotter(config);
using var stream = spotter.CreateStream();
var samples = await source.GetSamplesAsync(0);
stream.AcceptWaveform((int)source.SampleRate, samples.ToArray());
stream.InputFinished();
while (spotter.IsReady(stream))
{
    spotter.Decode(stream);
    var keyword = spotter.GetResult(stream).Keyword;
    if (!string.IsNullOrEmpty(keyword))
    {
        Console.WriteLine(keyword);
        spotter.Reset(stream);
    }
}
```

The example prints `LIGHT UP`. The keywords file uses the model’s tokenization. See the [Sherpa keyword spotting guide](https://k2-fsa.github.io/sherpa/onnx/kws/index.html) to prepare your own phrases.

## Diagnose Linux native library conflicts

Sherpa’s runtime packages supply both `libsherpa-onnx-c-api.so` and `libonnxruntime.so`. If loading the C API fails with a missing `VERS_*` symbol, inspect the app’s published native libraries and run `dotnet list package --include-transitive`. A separate ONNX Runtime package can introduce a different binary with the same name. EchoSharp’s Sherpa component needs only the native runtime that ships with Sherpa. Other components in the same application can have their own runtime requirements.
