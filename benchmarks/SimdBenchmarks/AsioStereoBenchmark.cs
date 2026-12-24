using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BenchmarkDotNet.Attributes;
using KeyAsio.Asio;
using NAudio.Wave;
using NAudio.Wave.Asio;

namespace SimdBenchmarks;

[MemoryDiagnoser]
[SupportedOSPlatform("windows")]
public unsafe class AsioStereoBenchmark
{
    private const int Frames = 128;
    private readonly IntPtr[] _outputs = new IntPtr[2];
    private IntPtr _input;
    private AsioSampleConvertor.SampleConvertor _upstream;
    private AsioSampleConvertor.SampleConvertor _selected;

    [Params(AsioSampleType.Float32LSB, AsioSampleType.Int32LSB, AsioSampleType.Int16LSB)]
    public AsioSampleType Format { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var source = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        _upstream = AsioSampleConvertor.SelectSampleConvertor(source, Format);
        _selected = StereoSampleConverter.SelectSampleConvertor(source, Format);

        // Use one allocation for the interleaved input and the two planar driver buffers.
        _input = (IntPtr)NativeMemory.Alloc(4 * Frames, sizeof(float));
        _outputs[0] = _input + 2 * Frames * sizeof(float);
        _outputs[1] = _input + 3 * Frames * sizeof(float);
        for (int i = 0; i < Frames * 2; i++)
            ((float*)_input)[i] = (float)Math.Sin(i * 0.1);
    }

    [Benchmark(Baseline = true)]
    public void NAudio() => _upstream(_input, _outputs, 2, Frames);

    [Benchmark]
    public void KeyAsio() => _selected(_input, _outputs, 2, Frames);

    [GlobalCleanup]
    public void Cleanup() => NativeMemory.Free((void*)_input);
}
