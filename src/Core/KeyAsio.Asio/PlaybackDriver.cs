using System;
using NAudio.Wave.Asio;

namespace KeyAsio.Asio;

// AsioDevice calls this overload for a null BufferSize on both InitPlayback and Reinitialize.
// By then SetSampleRate and DisposeBuffers have refreshed the driver's capabilities.
internal sealed class PlaybackDriver(AsioDriver driver) : NAudio.Wave.Asio.AsioDriverExt(driver)
{
    internal Func<AsioDriverCapability, int?>? SelectBufferSize { get; set; }

    public new int CreateBuffers(int numberOfOutputChannels, int numberOfInputChannels, bool useMaxBufferSize)
    {
        if (!useMaxBufferSize && SelectBufferSize?.Invoke(Capabilities) is int frames)
            return base.CreateBuffers(numberOfOutputChannels, numberOfInputChannels, frames);

        return base.CreateBuffers(numberOfOutputChannels, numberOfInputChannels, useMaxBufferSize);
    }
}
