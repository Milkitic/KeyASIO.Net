// based on Cookbook formulae for audio EQ biquad filter coefficients
// http://www.musicdsp.org/files/Audio-EQ-Cookbook.txt
// by Robert Bristow-Johnson  <rbj@audioimagination.com>

//    alpha = sin(w0)/(2*Q)                                       (case: Q)
//          = sin(w0)*sinh( ln(2)/2 * BW * w0/sin(w0) )           (case: BW)
//          = sin(w0)/2 * sqrt( (A + 1/A)*(1/S - 1) + 2 )         (case: S)
// Q: (the EE kind of definition, except for peakingEQ in which A*Q is
// the classic EE Q.  That adjustment in definition was made so that
// a boost of N dB followed by a cut of N dB for identical Q and
// f0/Fs results in a precisely flat unity gain filter or "wire".)
//
// BW: the bandwidth in octaves (between -3 dB frequencies for BPF
// and notch or between midpoint (dBgain/2) gain frequencies for
// peaking EQ)
//
// S: a "shelf slope" parameter (for shelving EQ only).  When S = 1,
// the shelf slope is as steep as it can be and remain monotonically
// increasing or decreasing gain with frequency.  The shelf slope, in
// dB/octave, remains proportional to S for all other values for a
// fixed f0/Fs and dBgain.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace KeyAsio.Core.Audio.SampleProviders;

/// <summary>
/// 双二阶滤波器 (Direct Form I)
/// 基于 Robert Bristow-Johnson (RBJ) Audio EQ Cookbook
/// </summary>
internal class EnhancedBiQuadFilter
{
    // 归一化后的系数
    protected double _b0, _b1, _b2, _a1, _a2;

    // 内部状态
    private double _x1, _x2, _y1, _y2;

    /// <summary>
    /// 创建一个新的滤波器实例
    /// </summary>
    public EnhancedBiQuadFilter()
    {
        Reset();
    }

    /// <summary>
    /// 重置滤波器状态（清除历史采样），通常在播放停止或切换歌曲时调用
    /// </summary>
    public virtual void Reset()
    {
        _x1 = _x2 = _y1 = _y2 = 0;
        // 默认设置为透传
        SetCoefficients(1, 0, 0, 1, 0, 0);
    }

    /// <summary>
    /// 核心计算：设置系数并归一化
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void SetCoefficients(double aa0, double aa1, double aa2, double b0, double b1, double b2)
    {
        // 预先计算 1/a0，将除法转换为乘法
        double invAA0 = 1.0 / aa0;

        _b0 = b0 * invAA0;
        _b1 = b1 * invAA0;
        _b2 = b2 * invAA0;

        // 反转符号，优化加法运算
        _a1 = -aa1 * invAA0;
        _a2 = -aa2 * invAA0;
    }

    /// <summary>
    /// 处理音频块
    /// </summary>
    /// <param name="input">输入数据</param>
    /// <param name="output">输出数据 (可以是同一个 span 进行原地处理)</param>
    public virtual void ProcessBlock(ReadOnlySpan<float> input, Span<float> output)
    {
        double b0 = _b0, b1 = _b1, b2 = _b2, a1 = _a1, a2 = _a2;
        double x1 = _x1, x2 = _x2, y1 = _y1, y2 = _y2;

        // 获取 Span 的引用以消除边界检查
        ref float inRef = ref MemoryMarshal.GetReference(input);
        ref float outRef = ref MemoryMarshal.GetReference(output);
        int len = Math.Min(input.Length, output.Length);

        for (int i = 0; i < len; i++)
        {
            double inSample = Unsafe.Add(ref inRef, i);

            // Direct Form I 差分方程
            // y[n] = b0*x[n] + b1*x[n-1] + b2*x[n-2] + a1*y[n-1] + a2*y[n-2]
            double result = (b0 * inSample) + (b1 * x1) + (b2 * x2) + (a1 * y1) + (a2 * y2);

            x2 = x1;
            x1 = inSample;
            y2 = y1;
            y1 = result;

            // Anti-denormal: 强制极小值归零，防止 CPU 在处理极小浮点数时性能大幅下降
            if (Math.Abs(y1) < 1e-25) y1 = 0;

            Unsafe.Add(ref outRef, i) = (float)y1;
        }

        _x1 = x1;
        _x2 = x2;
        _y1 = y1;
        _y2 = y2;
    }

    /// <summary>
    /// 处理单个采样点
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Transform(float inSample)
    {
        // 使用 FMA
        double result = Math.FusedMultiplyAdd(_b0, inSample,
            Math.FusedMultiplyAdd(_b1, _x1,
                Math.FusedMultiplyAdd(_b2, _x2,
                    Math.FusedMultiplyAdd(_a1, _y1, _a2 * _y2))));

        _x2 = _x1;
        _x1 = inSample;
        _y2 = _y1;
        _y1 = result;

        if (Math.Abs(_y1) < 1e-25) _y1 = 0;

        return (float)_y1;
    }

    // =================================================================
    // 以下为滤波器参数设置方法 (Setters)
    // =================================================================

    public void SetLowPass(float sampleRate, float cutoffFrequency, float q)
    {
        double w0 = 2.0 * Math.PI * cutoffFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2.0 * q);

        double b0 = (1.0 - cosw0) / 2.0;
        double b1 = 1.0 - cosw0;
        double b2 = (1.0 - cosw0) / 2.0;
        double a0 = 1.0 + alpha;
        double a1 = -2.0 * cosw0;
        double a2 = 1.0 - alpha;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }

    public void SetHighPass(float sampleRate, float cutoffFrequency, float q)
    {
        double w0 = 2.0 * Math.PI * cutoffFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2.0 * q);

        double b0 = (1.0 + cosw0) / 2.0;
        double b1 = -(1.0 + cosw0);
        double b2 = (1.0 + cosw0) / 2.0;
        double a0 = 1.0 + alpha;
        double a1 = -2.0 * cosw0;
        double a2 = 1.0 - alpha;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }

    public void SetBandPassConstantSkirt(float sampleRate, float centreFrequency, float q)
    {
        double w0 = 2.0 * Math.PI * centreFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double sinw0 = Math.Sin(w0);
        double alpha = sinw0 / (2.0 * q);

        double b0 = sinw0 / 2.0;
        double b1 = 0;
        double b2 = -sinw0 / 2.0;
        double a0 = 1.0 + alpha;
        double a1 = -2.0 * cosw0;
        double a2 = 1.0 - alpha;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }

    public void SetBandPassConstantPeak(float sampleRate, float centreFrequency, float q)
    {
        double w0 = 2.0 * Math.PI * centreFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double sinw0 = Math.Sin(w0);
        double alpha = sinw0 / (2.0 * q);

        double b0 = alpha;
        double b1 = 0;
        double b2 = -alpha;
        double a0 = 1.0 + alpha;
        double a1 = -2.0 * cosw0;
        double a2 = 1.0 - alpha;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }

    public void SetNotch(float sampleRate, float centreFrequency, float q)
    {
        double w0 = 2.0 * Math.PI * centreFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double sinw0 = Math.Sin(w0);
        double alpha = sinw0 / (2.0 * q);

        double b0 = 1.0;
        double b1 = -2.0 * cosw0;
        double b2 = 1.0;
        double a0 = 1.0 + alpha;
        double a1 = -2.0 * cosw0;
        double a2 = 1.0 - alpha;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }

    public void SetAllPass(float sampleRate, float centreFrequency, float q)
    {
        double w0 = 2.0 * Math.PI * centreFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double sinw0 = Math.Sin(w0);
        double alpha = sinw0 / (2.0 * q);

        double b0 = 1.0 - alpha;
        double b1 = -2.0 * cosw0;
        double b2 = 1.0 + alpha;
        double a0 = 1.0 + alpha;
        double a1 = -2.0 * cosw0;
        double a2 = 1.0 - alpha;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }

    public void SetPeakingEq(float sampleRate, float centreFrequency, float q, float dbGain)
    {
        double w0 = 2.0 * Math.PI * centreFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double sinw0 = Math.Sin(w0);
        double alpha = sinw0 / (2.0 * q);
        // A = 10^(dB/40)
        double a = Math.Pow(10.0, dbGain / 40.0);

        double b0 = 1.0 + alpha * a;
        double b1 = -2.0 * cosw0;
        double b2 = 1.0 - alpha * a;
        double a0 = 1.0 + alpha / a;
        double a1 = -2.0 * cosw0;
        double a2 = 1.0 - alpha / a;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }

    public void SetLowShelf(float sampleRate, float cutoffFrequency, float shelfSlope, float dbGain)
    {
        double w0 = 2.0 * Math.PI * cutoffFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double sinw0 = Math.Sin(w0);
        double a = Math.Pow(10.0, dbGain / 40.0);
        double alpha = sinw0 / 2.0 * Math.Sqrt((a + 1.0 / a) * (1.0 / shelfSlope - 1.0) + 2.0);
        double temp = 2.0 * Math.Sqrt(a) * alpha;

        double b0 = a * ((a + 1.0) - (a - 1.0) * cosw0 + temp);
        double b1 = 2.0 * a * ((a - 1.0) - (a + 1.0) * cosw0);
        double b2 = a * ((a + 1.0) - (a - 1.0) * cosw0 - temp);
        double a0 = (a + 1.0) + (a - 1.0) * cosw0 + temp;
        double a1 = -2.0 * ((a - 1.0) + (a + 1.0) * cosw0);
        double a2 = (a + 1.0) + (a - 1.0) * cosw0 - temp;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }

    public void SetHighShelf(float sampleRate, float cutoffFrequency, float shelfSlope, float dbGain)
    {
        double w0 = 2.0 * Math.PI * cutoffFrequency / sampleRate;
        double cosw0 = Math.Cos(w0);
        double sinw0 = Math.Sin(w0);
        double a = Math.Pow(10.0, dbGain / 40.0);
        double alpha = sinw0 / 2.0 * Math.Sqrt((a + 1.0 / a) * (1.0 / shelfSlope - 1.0) + 2.0);
        double temp = 2.0 * Math.Sqrt(a) * alpha;

        double b0 = a * ((a + 1.0) + (a - 1.0) * cosw0 + temp);
        double b1 = -2.0 * a * ((a - 1.0) + (a + 1.0) * cosw0);
        double b2 = a * ((a + 1.0) + (a - 1.0) * cosw0 - temp);
        double a0 = (a + 1.0) - (a - 1.0) * cosw0 + temp;
        double a1 = 2.0 * ((a - 1.0) - (a + 1.0) * cosw0);
        double a2 = (a + 1.0) - (a - 1.0) * cosw0 - temp;

        SetCoefficients(a0, a1, a2, b0, b1, b2);
    }
}
