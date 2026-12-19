// Licensed under the MIT license: https://opensource.org/licenses/MIT

using System.Runtime.Versioning;
using EchoSharp.Audio;
using NAudio.Wave;
using NLayer.NAudioSupport;

namespace EchoSharp.NAudio;

public class Mp3AudioSource : PcmStreamSource
{
    private readonly WaveStream reader;

    [SupportedOSPlatform("windows")]
    public Mp3AudioSource(Mp3FileReader mp3FileReader, bool leaveOpen = false, int bufferLength = DefaultBufferLength, IChannelAggregationStrategy? aggregationStrategy = null)
        : this((WaveStream)mp3FileReader, leaveOpen, bufferLength, aggregationStrategy)
    {
    }

    public Mp3AudioSource(string fileName, int bufferLength = DefaultBufferLength, IChannelAggregationStrategy? aggregationStrategy = null)
        : this(new Pcm16Stream(new ManagedMpegStream(fileName)), false, bufferLength, aggregationStrategy)
    {
    }

    private Mp3AudioSource(WaveStream reader, bool leaveOpen, int bufferLength, IChannelAggregationStrategy? aggregationStrategy)
        : base(reader, leaveOpen, bufferLength, aggregationStrategy)
    {
        this.reader = reader;
    }

    public override TimeSpan Duration => reader.TotalTime;
    public override TimeSpan TotalDuration => reader.TotalTime;
    public override uint SampleRate => (uint)reader.WaveFormat.SampleRate;
    public override long FramesCount => reader.Length / reader.BlockAlign;
    public override bool IsInitialized => true;
    public override ushort BitsPerSample => (ushort)reader.WaveFormat.BitsPerSample;
    protected override int DataChunkOffset => 0;
    protected override ushort SourceChannelCount => (ushort)reader.WaveFormat.Channels;

    public override Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // NLayer emits IEEE floats. PcmStreamSource consumes integer PCM, so use
    // NAudio's converter and translate byte positions between the two formats.
    private sealed class Pcm16Stream(ManagedMpegStream decoded) : WaveStream
    {
        private readonly IWaveProvider pcm = decoded.ToSampleProvider().ToWaveProvider16();

        public override WaveFormat WaveFormat => pcm.WaveFormat;
        public override long Length => decoded.Length / 2;

        public override long Position
        {
            get => decoded.Position / 2;
            set
            {
                // NLayer seeks to MPEG frame boundaries. Decode a short lead-in
                // to restore the bit reservoir, then skip to the exact PCM frame.
                const int leadInFrames = 10 * 1152;
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                var target = Math.Min(value, Length) * 2;
                decoded.Position = Math.Max(0, target - leadInFrames * decoded.BlockAlign);
                Span<byte> scratch = stackalloc byte[4096];
                var remaining = target - decoded.Position;
                while (remaining > 0)
                {
                    var count = (int)Math.Min(remaining, scratch.Length);
                    decoded.ReadExactly(scratch[..count]);
                    remaining -= count;
                }
            }
        }

        public override int Read(Span<byte> buffer) => pcm.Read(buffer);
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                decoded.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
