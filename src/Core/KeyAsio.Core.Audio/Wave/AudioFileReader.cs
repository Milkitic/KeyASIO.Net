using System.Runtime.InteropServices;
using KeyAsio.Core.Audio.Utils;
using NAudio;
using NAudio.Dmo;
using NAudio.MediaFoundation;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KeyAsio.Core.Audio.Wave;

public class AudioFileReader : WaveStream, ISampleProvider
{
    private readonly VolumeSampleProvider _sampleChannel;
    private readonly int _destBytesPerSample;
    private readonly int _sourceBytesPerSample;
    private readonly Lock _lockObject;
    private readonly Stream _stream;
    private bool _isDisposed;
    private WaveStream _readerStream = null!;

    public AudioFileReader(string fileName)
        : this(File.Open(fileName, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
    }

    public AudioFileReader(byte[] buffer, int index, int count)
        : this(new MemoryStream(buffer, index, count))
    {
    }

    public AudioFileReader(Stream stream)
    {
        if (!stream.CanSeek) throw new ArgumentException("Stream must be seekable.", nameof(stream));

        _lockObject = new Lock();
        _stream = stream;
        _stream.Seek(0, SeekOrigin.Begin);
        if (_stream is FileStream fs)
        {
            FileName = fs.Name;
        }
        else
        {
            FileName = "stream" + Guid.NewGuid();
        }

        try
        {
            CreateReaderStream(_stream);
            _sourceBytesPerSample = ReaderStream.WaveFormat.BlockAlign;
            _sampleChannel = new VolumeSampleProvider(ReaderStream.ToSampleProvider());
            _destBytesPerSample = _sampleChannel.WaveFormat.BlockAlign;
            Length = SourceToDest(ReaderStream.Length);
        }
        catch
        {
            _readerStream?.Dispose();
            _stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// File Name
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// WaveFormat of this stream
    /// </summary>
    public override WaveFormat WaveFormat => _sampleChannel.WaveFormat;

    /// <summary>
    /// Length of this stream (in bytes)
    /// </summary>
    public override long Length { get; }

    /// <summary>
    /// Actual based WaveStream 
    /// </summary>
    public WaveStream ReaderStream
    {
        get
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(ReaderStream));
            return _readerStream;
        }
        private set
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(ReaderStream));
            _readerStream = value;
        }
    }

    /// <summary>
    /// Position of this stream (in bytes)
    /// </summary>
    public override long Position
    {
        get
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(ReaderStream));
            return SourceToDest(ReaderStream.Position);
        }
        set
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(ReaderStream));
            lock (_lockObject) ReaderStream.Position = DestToSource(value);
        }
    }

    public float Volume
    {
        get => _sampleChannel.Volume;
        set => _sampleChannel.Volume = value;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer) =>
        Read(MemoryMarshal.Cast<byte, float>(buffer)) * sizeof(float);

    public int Read(Span<float> buffer)
    {
        lock (_lockObject)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            return _sampleChannel.Read(buffer);
        }
    }

    private void CreateReaderStream(Stream sourceStream)
    {
        var fileFormat = FileFormatHelper.DetermineFileFormatFromStream(sourceStream);
        sourceStream.Seek(0, SeekOrigin.Begin);

        if (fileFormat == FileFormat.Wav)
        {
            ReaderStream = new WaveFileReader(sourceStream);
            if (ReaderStream.WaveFormat.AsStandardWaveFormat().Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat)
            {
                return;
            }

            try
            {
                var readerStream = WaveFormatConversionStream.CreatePcmStream(ReaderStream);
                readerStream = new BlockAlignReductionStream(readerStream);
                ReaderStream = readerStream;
            }
            catch (MmException ex) when (ex.Function == "acmFormatSuggest")
            {
                ReaderStream.Dispose();
                sourceStream.Position = 0;
                ReaderStream = GetMediaFoundationReader(sourceStream);
            }
        }
        else if (fileFormat is FileFormat.Mp3Id3 or FileFormat.Mp3)
        {
            ReaderStream = CreateMp3ReaderStream(sourceStream);
        }
        else if (fileFormat == FileFormat.Ogg)
        {
            ReaderStream = new VorbisWaveReader(sourceStream);
        }
        else if (fileFormat == FileFormat.Aiff)
        {
            ReaderStream = new AiffFileReader(sourceStream);
        }
        else
        {
            ReaderStream = GetMediaFoundationReader(sourceStream);
        }
    }

    private static WaveStream CreateMp3ReaderStream(Stream sourceStream)
    {
        // IMPORTANT: Do NOT use MediaFoundationReader for MP3 files.
        // MF automatically strips the MP3 encoder delay (LAME/Xing gapless info),
        // but osu! uses BASS with BASS_CONFIG_MP3_OLDGAPS=1 which retains all samples.
        // This mismatch causes a per-file fixed timing offset that varies between files.
        // Any MP3 fallback must therefore remain frame-based rather than switching to MF.
        List<Exception> decodeExceptions = [];

        try
        {
            return new Mp3FileReaderBase(sourceStream,
                static mp3Format => new AcmMp3FrameDecompressor(mp3Format));
        }
        catch (Exception ex)
        {
            decodeExceptions.Add(ex);
        }

        sourceStream.Seek(0, SeekOrigin.Begin);

        try
        {
            return new Mp3FileReaderBase(sourceStream,
                static mp3Format => new DmoMp3FrameDecompressor(mp3Format));
        }
        catch (Exception ex)
        {
            decodeExceptions.Add(ex);
            throw new NotSupportedException(
                "Unable to decode MP3 while preserving the encoder-delay semantics required for osu! sync.",
                new AggregateException(decodeExceptions));
        }
    }

    /// <summary>
    /// Helper to convert source to dest bytes
    /// </summary>
    private long SourceToDest(long sourceBytes)
    {
        return _sourceBytesPerSample switch
        {
            1 => _destBytesPerSample * (sourceBytes),
            2 => _destBytesPerSample * (sourceBytes >> 1),
            4 => _destBytesPerSample * (sourceBytes >> 2),
            8 => _destBytesPerSample * (sourceBytes >> 3),
            _ => _destBytesPerSample * (sourceBytes / _sourceBytesPerSample)
        };
    }

    /// <summary>
    /// Helper to convert dest to source bytes
    /// </summary>
    private long DestToSource(long destBytes)
    {
        return _destBytesPerSample switch
        {
            1 => _sourceBytesPerSample * (destBytes),
            2 => _sourceBytesPerSample * (destBytes >> 1),
            4 => _sourceBytesPerSample * (destBytes >> 2),
            8 => _sourceBytesPerSample * (destBytes >> 3),
            _ => _sourceBytesPerSample * (destBytes / _destBytesPerSample)
        };
    }

    private static StreamMediaFoundationReader GetMediaFoundationReader(Stream sourceStream)
    {
        var os = Environment.OSVersion;
        if (os is not { Platform: PlatformID.Win32NT, Version.Major: >= 6 }) // Vista
            throw new NotSupportedException("No available generic media reader for OS: " + os.VersionString + ".");

        try
        {
            return new StreamMediaFoundationReader(sourceStream);
        }
        catch (COMException ex) when (ex.HResult == MediaFoundationErrors.MF_E_UNSUPPORTED_BYTESTREAM_TYPE)
        {
            throw new NotSupportedException("Unsupported file format or invalid file content.", ex);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_isDisposed)
        {
            _isDisposed = true;
            _readerStream.Dispose();
            _stream.Dispose();
        }

        base.Dispose(disposing);
    }
}
