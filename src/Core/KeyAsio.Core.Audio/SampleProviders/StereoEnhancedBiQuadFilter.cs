using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace KeyAsio.Core.Audio.SampleProviders;

internal sealed class StereoEnhancedBiQuadFilter : EnhancedBiQuadFilter
{
    // VDAZ (Very small Denormal Anti-Zero) 常量
    // 一个极小的直流偏置，防止浮点下溢
    private static readonly Vector128<double> s_vdazOffset = Vector128.Create(1e-25);

    private Vector128<double> _v_x1, _v_x2, _v_y1, _v_y2;

    public override void Reset()
    {
        // Call base to reset scalar state (though not used for stereo processing)
        base.Reset();
        _v_x1 = _v_x2 = _v_y1 = _v_y2 = Vector128<double>.Zero;
    }

    public override void ProcessBlock(ReadOnlySpan<float> input, Span<float> output)
    {
        // 确保处理长度对齐
        int len = Math.Min(input.Length, output.Length) & ~1;

        // 广播系数
        var b0 = Vector128.Create(_b0);
        var b1 = Vector128.Create(_b1);
        var b2 = Vector128.Create(_b2);
        var a1 = Vector128.Create(_a1);
        var a2 = Vector128.Create(_a2);

        var x1 = _v_x1;
        var x2 = _v_x2;
        var y1 = _v_y1;
        var y2 = _v_y2;
        var vdaz = s_vdazOffset;

        // 使用 Unsafe 避免边界检查
        ref float inRef = ref MemoryMarshal.GetReference(input);
        ref float outRef = ref MemoryMarshal.GetReference(output);

        for (int i = 0; i < len; i += 2)
        {
            // 加载 L/R 数据
            // 注意：这里假设内存是对齐的，如果不确定，可能需要 Unsafe.ReadUnaligned
            double inL = Unsafe.Add(ref inRef, i);
            double inR = Unsafe.Add(ref inRef, i + 1);
            var inSample = Vector128.Create(inL, inR);

            // SIMD 计算: y[n] = b0*x[n] + b1*x[n-1] + b2*x[n-2] + a1*y[n-1] + a2*y[n-2]
            // 依赖 JIT 将其编译为 FMA 指令 (如果支持)
            // 加入 + vdaz 防止非规格化数 (Anti-Denormal)
            var result = (b0 * inSample) + (b1 * x1) + (b2 * x2) + (a1 * y1) + (a2 * y2) + vdaz;

            // 减去 vdaz 恢复原始值 (可选，如果不减去，输出会有 1e-25 的直流偏置，通常可忽略)
            // result = result - vdaz;
            // 音频中通常直接保留这个极小偏置，因为它能持续防止后续级联滤波器的下溢

            x2 = x1;
            x1 = inSample;
            y2 = y1;
            y1 = result;

            // 写入输出
            Unsafe.Add(ref outRef, i) = (float)y1.GetElement(0);
            Unsafe.Add(ref outRef, i + 1) = (float)y1.GetElement(1);
        }

        _v_x1 = x1;
        _v_x2 = x2;
        _v_y1 = y1;
        _v_y2 = y2;
    }
}
