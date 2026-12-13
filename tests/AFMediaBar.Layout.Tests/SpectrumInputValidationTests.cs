using System.Reflection;
using System.Runtime.InteropServices;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>只使用内存中的浮点帧测试采集解码。 / Test capture decoding with in-memory floating-point frames only.</summary>
[TestClass]
public sealed class SpectrumInputValidationTests
{
    [DataTestMethod]
    [DataRow(1, false)]
    [DataRow(2, false)]
    [DataRow(8, false)]
    [DataRow(2, true)]
    [DataRow(8, true)]
    public void Bug231_BadFloatDoesNotPoisonWarmSpectrumOrDiscardAdjacentChannels(int channels, bool padded)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using var monitor = new AudioMonitorService();
        FieldInfo Field(string name) => typeof(AudioMonitorService).GetField(name, flags)!;
        int stride = channels + (padded ? 1 : 0);
        Field("_sampleRate").SetValue(monitor, 48000);
        Field("_channelCount").SetValue(monitor, channels);
        Field("_blockAlign").SetValue(monitor, sizeof(float) * stride);
        Field("_bitsPerSample").SetValue(monitor, 32);
        Field("_formatTag").SetValue(monitor, (ushort)3);
        var decode = typeof(AudioMonitorService).GetMethod("DecodeFrames", flags)!.CreateDelegate<Func<nint, int, bool>>(monitor);
        var spectrum = typeof(AudioMonitorService).GetMethod("CalculateSpectrum", flags)!.CreateDelegate<Action<float[], int>>(monitor);
        var bands = new float[24];
        const int frames = 512;
        var data = new float[frames * stride];
        bool Read()
        {
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                bool audible = decode(pin.AddrOfPinnedObject(), frames);
                Field("_shortFftReady").SetValue(monitor, false);
                spectrum(bands, bands.Length);
                return audible;
            }
            finally { pin.Free(); }
        }

        for (int i = 0; i < frames; i++)
            data.AsSpan(i * stride, channels).Fill(0.5f * MathF.Sin(2f * MathF.PI * 7 * i / frames));
        Assert.IsTrue(Read());
        Assert.IsTrue(bands.Max() > 0.4);
        const int sample = 231;
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            int write = (int)Field("_sampleWriteIndex").GetValue(monitor)!;
            float original = data[sample * stride];
            data[sample * stride] = bad;
            Assert.IsTrue(Read());
            Assert.AreEqual(bad, data[sample * stride], "The capture packet is read-only.");
            data[sample * stride] = original;
            Assert.IsTrue(bands.All(float.IsFinite) && bands.Max() > 0.4);
            var mono = (float[])Field("_sampleRing").GetValue(monitor)!;
            Assert.AreEqual(original * (channels - 1) / channels, mono[(write + sample) % mono.Length], 0.000001);
            Assert.IsTrue(((float[])Field("_spectrumChannels").GetValue(monitor)!).All(float.IsFinite));
            Assert.IsTrue(Read());
            Assert.IsTrue(bands.All(float.IsFinite) && bands.Max() > 0.4);
        }

        Array.Clear(data);
        data[0] = float.NegativeInfinity;
        data[stride] = float.PositiveInfinity;
        data[stride * 2] = float.NaN;
        Assert.IsFalse(Read(), "Invalid samples alone cannot wake a silent stream.");
        Assert.IsTrue(bands.All(x => x == 0));
    }
}
