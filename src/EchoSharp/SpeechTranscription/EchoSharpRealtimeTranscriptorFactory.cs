// Licensed under the MIT license: https://opensource.org/licenses/MIT

using EchoSharp.VoiceActivityDetection;

namespace EchoSharp.SpeechTranscription;

/// <summary>
/// Creates realtime transcriptors that use a separate <see cref="IVadDetector"/> per transcription session.
/// </summary>
public class EchoSharpRealtimeTranscriptorFactory(
    ISpeechTranscriptorFactory speechTranscriptorFactory,
    IVadDetectorFactory vadDetectorFactory,
    ISpeechTranscriptorFactory? recognizingSpeechTranscriptorFactory = null,
    EchoSharpRealtimeOptions? echoSharpOptions = null,
    VadDetectorOptions? vadDetectorOptions = null)
    : IRealtimeSpeechTranscriptorFactory
{
    public IRealtimeSpeechTranscriptor Create(RealtimeSpeechTranscriptorOptions options)
    {
        return new EchoSharpRealtimeTranscriptor(
            speechTranscriptorFactory,
            () => vadDetectorFactory.CreateVadDetector(vadDetectorOptions ?? new VadDetectorOptions()),
            recognizingSpeechTranscriptorFactory,
            options,
            echoSharpOptions ?? new EchoSharpRealtimeOptions());
    }
}
