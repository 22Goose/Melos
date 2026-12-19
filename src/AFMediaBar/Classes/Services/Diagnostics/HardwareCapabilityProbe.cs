using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using AFMediaBar.Classes.Interop;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 一次启动探测采集到的本机图形与计算硬件能力快照（不可变，便于策略单元测试与界面诊断展示）。
/// Immutable snapshot of host GPU, memory, CPU, and WPF rendering capabilities captured once at startup for tier resolution and diagnostics.
/// </summary>
/// <param name="AdapterName">WPF 合成器实际运行所在的 DXGI 显示适配器名称。/ Name of the DXGI adapter backing WPF's compositor.</param>
/// <param name="DedicatedVramMiB">适配器专用显存（MiB）；核显通常小于 512 MiB，独显通常在 2048 MiB 以上。/ Dedicated video memory in MiB (typically &lt; 512 MiB on iGPUs, &gt;= 2048 MiB on dGPUs).</param>
/// <param name="SharedSystemMemoryMiB">适配器可借用的共享系统内存（MiB）。/ Shared system memory available to the adapter in MiB.</param>
/// <param name="IsSoftwareAdapter">是否命中 DXGI 软件渲染适配器（WARP / Microsoft Basic Render Driver）。/ Whether the selected adapter is a DXGI software adapter (WARP / Basic Render Driver).</param>
/// <param name="TotalRamGiB">系统物理总内存（GiB）。/ Total physical system RAM in GiB.</param>
/// <param name="LogicalCoreCount">系统逻辑处理器核心数。/ Number of logical CPU cores.</param>
/// <param name="WpfRenderTier">WPF 渲染等级（0 软件、1 部分硬件、2 完整硬件）。/ WPF rendering tier (0 software, 1 partial hardware, 2 full hardware).</param>
/// <param name="SupportsPixelShader3">当前 WPF 渲染路径是否支持 Pixel Shader 3.0。/ Whether WPF reports Pixel Shader 3.0 hardware support.</param>
/// <param name="IsSoftwareRendering">进程是否被强制运行在纯软件渲染模式（<c>RenderMode.SoftwareOnly</c>）。/ Whether WPF process render mode is forced to software-only.</param>
/// <param name="VendorId">DXGI PCI 厂商编号（0 表示未知）。/ DXGI PCI vendor ID (0 when unavailable).</param>
/// <param name="DxgiAvailable">DXGI 1.1 探测是否成功读取到适配器信息。/ Whether DXGI 1.1 adapter enumeration succeeded.</param>
public sealed record HardwareCapabilitySnapshot(
    string AdapterName,
    double DedicatedVramMiB,
    double SharedSystemMemoryMiB,
    bool IsSoftwareAdapter,
    double TotalRamGiB,
    int LogicalCoreCount,
    int WpfRenderTier,
    bool SupportsPixelShader3,
    bool IsSoftwareRendering,
    uint VendorId = 0,
    bool DxgiAvailable = true)
{
    /// <summary>无法探测或尚未探测时的安全回退快照。/ Safe fallback snapshot used before startup probing completes.</summary>
    public static HardwareCapabilitySnapshot Unknown { get; } = new(
        AdapterName: string.Empty,
        DedicatedVramMiB: 0,
        SharedSystemMemoryMiB: 0,
        IsSoftwareAdapter: false,
        TotalRamGiB: 8.0,
        LogicalCoreCount: Math.Max(1, Environment.ProcessorCount),
        WpfRenderTier: 2,
        SupportsPixelShader3: true,
        IsSoftwareRendering: false,
        VendorId: 0,
        DxgiAvailable: false);
}

/// <summary>
/// 轻量级硬件能力探测器：仅使用 DXGI 1.1、<c>GlobalMemoryStatusEx</c> 与 WPF <see cref="RenderCapability"/>，
/// 在启动时读取显卡显存、内存与核心数（约 1–2 ms，零 WMI、零额外依赖）。
/// Lightweight hardware capability probe using DXGI 1.1, <c>GlobalMemoryStatusEx</c>, and WPF <see cref="RenderCapability"/>
/// (~1–2 ms at startup, zero WMI, zero third-party packages).
/// </summary>
public static class HardwareCapabilityProbe
{
    private const double BytesPerMiB = 1024d * 1024d;
    private const double BytesPerGiB = 1024d * 1024d * 1024d;
    private const uint MaxAdapterScanCount = 16;

    /// <summary>
    /// 探测当前机器的图形、内存、CPU 与 WPF 渲染能力；任意单个原生查询失败均安全降级而不抛出。
    /// Probes the current machine's GPU, RAM, CPU, and WPF rendering capabilities; any native probe failure degrades safely without throwing.
    /// </summary>
    public static HardwareCapabilitySnapshot Probe()
    {
        var host = HardwareCapabilitySnapshot.Unknown with
        {
            TotalRamGiB = ProbeTotalRamGiB(),
            LogicalCoreCount = Math.Max(1, Environment.ProcessorCount)
        };
        return MergeGraphics(host, ProbePrimaryDxgiAdapter(), ProbeWpfRenderCapabilities(host));
    }

    // Recreate the DXGI factory off the UI thread after a display transition.
    // WPF capabilities belong to the dispatcher and must be read after the await.
    internal static async Task<HardwareCapabilitySnapshot> RefreshGraphicsAsync(HardwareCapabilitySnapshot previous)
    {
        var adapter = await Task.Run(ProbePrimaryDxgiAdapter);
        var wpf = ProbeWpfRenderCapabilities(previous);
        return MergeGraphics(previous, adapter, wpf);
    }

    internal static HardwareCapabilitySnapshot MergeGraphics(HardwareCapabilitySnapshot previous,
        (string Name, double DedicatedVramMiB, double SharedSystemMemoryMiB, bool IsSoftwareAdapter, uint VendorId, bool Available) adapter,
        (int RenderTier, bool SupportsPixelShader3, bool IsSoftwareRendering) wpf)
    {
        // A dock can briefly expose no adapter. Keep the last valid description
        // but always honor a real WPF software fallback.
        var updated = previous with
        {
            WpfRenderTier = wpf.RenderTier,
            SupportsPixelShader3 = wpf.SupportsPixelShader3,
            IsSoftwareRendering = wpf.IsSoftwareRendering
        };
        return !adapter.Available ? updated : updated with
        {
            AdapterName = adapter.Name,
            DedicatedVramMiB = adapter.DedicatedVramMiB,
            SharedSystemMemoryMiB = adapter.SharedSystemMemoryMiB,
            IsSoftwareAdapter = adapter.IsSoftwareAdapter,
            VendorId = adapter.VendorId,
            DxgiAvailable = true
        };
    }

    private static (string Name, double DedicatedVramMiB, double SharedSystemMemoryMiB, bool IsSoftwareAdapter, uint VendorId, bool Available)
        ProbePrimaryDxgiAdapter()
    {
        NativeMethods.IDXGIFactory1? factory = null;
        try
        {
            var factoryIid = NativeMethods.IidIdxgifactory1;
            if (NativeMethods.CreateDXGIFactory1(ref factoryIid, out factory) < 0 || factory is null)
            {
                return (string.Empty, 0, 0, false, 0, false);
            }

            // DXGI lists the primary desktop output first. It is a budget hint,
            // not proof of which GPU renders every window on a hybrid laptop.
            NativeMethods.DxgiAdapterDesc1? fallbackDesc = null;

            for (uint index = 0; index < MaxAdapterScanCount; index++)
            {
                NativeMethods.IDXGIAdapter1? adapter = null;
                try
                {
                    int hr = factory.EnumAdapters1(index, out adapter);
                    if (hr == NativeMethods.DxgiErrorNotFound || hr < 0 || adapter is null)
                    {
                        break;
                    }

                    if (adapter.GetDesc1(out var desc) < 0)
                    {
                        continue;
                    }

                    bool isSoftware = (desc.Flags & NativeMethods.DxgiAdapterFlagSoftware) != 0;
                    if (index == 0 && !isSoftware)
                    {
                        return FormatAdapterDesc(desc, isSoftware: false);
                    }

                    fallbackDesc ??= desc;
                    if (!isSoftware)
                    {
                        return FormatAdapterDesc(desc, isSoftware: false);
                    }
                }
                finally
                {
                    ReleaseComObject(ref adapter);
                }
            }

            if (fallbackDesc is { } selected)
            {
                bool isSoftware = (selected.Flags & NativeMethods.DxgiAdapterFlagSoftware) != 0;
                return FormatAdapterDesc(selected, isSoftware);
            }

            return (string.Empty, 0, 0, false, 0, false);
        }
        catch
        {
            return (string.Empty, 0, 0, false, 0, false);
        }
        finally
        {
            ReleaseComObject(ref factory);
        }
    }

    private static (string Name, double DedicatedVramMiB, double SharedSystemMemoryMiB, bool IsSoftwareAdapter, uint VendorId, bool Available)
        FormatAdapterDesc(NativeMethods.DxgiAdapterDesc1 desc, bool isSoftware)
    {
        var name = (desc.Description ?? string.Empty).Trim();
        var dedicatedMiB = ((ulong)desc.DedicatedVideoMemory) / BytesPerMiB;
        var sharedMiB = ((ulong)desc.SharedSystemMemory) / BytesPerMiB;
        return (name, dedicatedMiB, sharedMiB, isSoftware, desc.VendorId, true);
    }

    private static double ProbeTotalRamGiB()
    {
        try
        {
            var status = NativeMethods.MemoryStatusEx.Create();
            if (NativeMethods.GlobalMemoryStatusEx(ref status) && status.TotalPhysical > 0)
            {
                return status.TotalPhysical / BytesPerGiB;
            }
        }
        catch
        {
            // Fall back safely when memory query is restricted.
        }

        return 8.0;
    }

    private static (int RenderTier, bool SupportsPixelShader3, bool IsSoftwareRendering) ProbeWpfRenderCapabilities(HardwareCapabilitySnapshot previous)
    {
        try
        {
            int tier = RenderCapability.Tier >> 16;
            bool supportsPs3 = RenderCapability.IsPixelShaderVersionSupported(3, 0);
            bool softwareOnly = RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly;
            return (tier, supportsPs3, softwareOnly);
        }
        catch
        {
            return (previous.WpfRenderTier, previous.SupportsPixelShader3, previous.IsSoftwareRendering);
        }
    }

    private static void ReleaseComObject<T>(ref T? comObject)
        where T : class
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                Marshal.ReleaseComObject(comObject);
            }
            catch
            {
            }
        }

        comObject = null;
    }
}
