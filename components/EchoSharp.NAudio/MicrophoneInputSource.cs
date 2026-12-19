// Licensed under the MIT license: https://opensource.org/licenses/MIT

using System.Runtime.Versioning;
using NAudio.Wave;
using EchoSharp.Audio;

namespace EchoSharp.NAudio;

/// <summary>
/// Represents a source that captures audio from a microphone.
/// </summary>
public class MicrophoneInputSource : AwaitableWaveFileSource
{
    private readonly IWaveIn microphoneIn;

    /// <summary>
    /// Gets the error reported by the recording device, or null if recording stopped normally.
    /// Check this property after the source has been flushed.
    /// </summary>
    public Exception? RecordingException { get; private set; }

    [SupportedOSPlatform("windows")]
    public MicrophoneInputSource(int deviceNumber = 0,
                                 int sampleRate = 16000,
                                 int bitsPerSample = 16,
                                 int channels = 1,
                                 bool storeSamples = true,
                                 bool storeBytes = false,
                                 int initialSizeFloats = DefaultInitialSize,
                                 int initialSizeBytes = DefaultInitialSize,
                                 IChannelAggregationStrategy? aggregationStrategy = null)
        : this(new WaveIn
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(sampleRate, bitsPerSample, channels)
        }, storeSamples, storeBytes, initialSizeFloats, initialSizeBytes, aggregationStrategy)
    {
    }

    internal MicrophoneInputSource(IWaveIn microphoneIn, bool storeSamples, bool storeBytes,
                                   int initialSizeFloats, int initialSizeBytes, IChannelAggregationStrategy? aggregationStrategy)
        : base(storeSamples, storeBytes, initialSizeFloats, initialSizeBytes, aggregationStrategy)
    {
        this.microphoneIn = microphoneIn;
        var format = microphoneIn.WaveFormat;
        Initialize(new AudioSourceHeader
        {
            BitsPerSample = (ushort)format.BitsPerSample,
            Channels = (ushort)format.Channels,
            SampleRate = (uint)format.SampleRate
        });

        microphoneIn.DataAvailable += WaveIn_DataAvailable;
        microphoneIn.RecordingStopped += MicrophoneIn_RecordingStopped;
    }

    public void StartRecording()
    {
        microphoneIn.StartRecording();
    }

    public void StopRecording()
    {
        microphoneIn.StopRecording();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            microphoneIn.DataAvailable -= WaveIn_DataAvailable;
            microphoneIn.RecordingStopped -= MicrophoneIn_RecordingStopped;
            microphoneIn.Dispose();
        }
        base.Dispose(disposing);
    }

    private void MicrophoneIn_RecordingStopped(object? sender, StoppedEventArgs e)
    {
        // This callback can run on a recording thread. Allow readers to drain the
        // remaining audio and inspect the original exception on their own thread.
        RecordingException = e.Exception;
        Flush();
    }

    private void WaveIn_DataAvailable(object? sender, WaveInEventArgs e)
    {
        WriteData(e.Buffer.AsMemory(0, e.BytesRecorded));
    }
}
