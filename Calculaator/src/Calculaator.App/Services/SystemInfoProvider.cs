using FinestSteelCalculator.Core.Services;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.17 arvuti andmed lehele Seaded → „Jõudlus” ja nestingu mälupiiri arvutusele: füüsiline ja vaba mälu
/// (<c>GlobalMemoryStatusEx</c>), loogiliste tuumade arv, graafikakaartide nimed (WMI <c>Win32_VideoController</c>, parim katse
/// 1 s ajapiiriga; varuks <c>EnumDisplayDevices</c>), WPF renderdusaste ja praegune <c>RenderOptions.ProcessRenderMode</c>.
/// Ükski meetod ei viska erindit ega näita dialoogi: mida lugeda ei õnnestu, on 0 või tühi loend.
/// </summary>
public static class SystemInfoProvider
{
    /// <summary>WMI päringu ajapiir (ms): aeglane või katkine WMI ei tohi lehte kinni hoida.</summary>
    public const int GpuTimeoutMs = 1000;

    private static readonly object GpuLock = new();
    private static IReadOnlyList<string>? _gpuNames;
    private static Task<IReadOnlyList<string>>? _gpuTask;

    /// <summary>Kust graafikakaartide nimed viimati saadi: „WMI”, „EnumDisplayDevices” või tühi (ei õnnestunud / pole veel loetud).</summary>
    public static string GpuSource { get; private set; } = string.Empty;

    /// <summary>Arvuti andmed praegu. Mälu, tuumad ja renderdus loetakse kohe (mikrosekundid); graafikakaartide nimed tulevad
    /// vahemälust, <paramref name="waitForGpu"/> = true ootab neid kuni <see cref="GpuTimeoutMs"/> (muidu on loend esimesel korral
    /// tühi ja <see cref="GpuNamesAsync"/> toob need taustal).</summary>
    public static SystemInfo Read(bool waitForGpu = false)
    {
        var (physical, free) = ReadMemory();
        IReadOnlyList<string> gpu = _gpuNames ?? (waitForGpu ? ReadGpuNames() : Array.Empty<string>());
        return new SystemInfo(physical, free, Environment.ProcessorCount, gpu, RenderTier(), ProcessRenderMode());
    }

    /// <summary>Füüsiline ja vaba mälu baitides; (0, 0), kui Windows vastust ei anna.</summary>
    public static (long Physical, long Free) ReadMemory()
    {
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref status))
                return ((long)Math.Min(status.ullTotalPhys, long.MaxValue), (long)Math.Min(status.ullAvailPhys, long.MaxValue));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException or SEHException) { }
        return (0, 0);
    }

    /// <summary>WPF renderdusaste 0–2 (<c>RenderCapability.Tier &gt;&gt; 16</c>): 0 = riistvarakiirendust pole, 2 = täielik.</summary>
    public static int RenderTier()
    {
        try { return RenderCapability.Tier >> 16; }
        catch (Exception) { return 0; }
    }

    /// <summary>Praegune <c>RenderOptions.ProcessRenderMode</c> tekstina („Default” / „SoftwareOnly”).</summary>
    public static string ProcessRenderMode()
    {
        try { return RenderOptions.ProcessRenderMode.ToString(); }
        catch (Exception) { return string.Empty; }
    }

    /// <summary>Graafikakaartide nimed taustal (vahemälus pärast esimest õnnestunud lugemist); ei viska kunagi.</summary>
    public static Task<IReadOnlyList<string>> GpuNamesAsync()
    {
        lock (GpuLock)
        {
            if (_gpuNames != null) return Task.FromResult(_gpuNames);
            return _gpuTask ??= Task.Run(ReadGpuNames);
        }
    }

    /// <summary>Graafikakaartide nimed sünkroonselt: WMI kuni <see cref="GpuTimeoutMs"/>, selle ebaõnnestumisel
    /// <c>EnumDisplayDevices</c>. Tühi loend = ei õnnestunud lugeda. Tulemus jääb vahemällu.</summary>
    public static IReadOnlyList<string> ReadGpuNames()
    {
        if (_gpuNames != null) return _gpuNames;
        IReadOnlyList<string> names = Clean(QueryWmiWithTimeout(GpuTimeoutMs));
        string source = "WMI";
        if (names.Count == 0)
        {
            names = Clean(EnumDisplayAdapters());
            source = "EnumDisplayDevices";
        }
        if (names.Count > 0)
            lock (GpuLock)
            {
                _gpuNames = names;
                GpuSource = source;
            }
        return names;
    }

    private static IReadOnlyList<string> Clean(IEnumerable<string> names)
        => names.Select(n => (n ?? string.Empty).Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>WMI eraldi taustalõimes (COM, hiline sidumine – System.Management paketti pole vaja): ajapiiri täitumisel
    /// jäetakse lõim omapäi lõpetama ja tulemus on tühi.</summary>
    private static List<string> QueryWmiWithTimeout(int timeoutMs)
    {
        var result = new List<string>();
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                var found = QueryWmi();
                lock (result) result.AddRange(found);
            }
            catch (Exception) { /* WMI puudub, on keelatud või katki: jääb tühjaks */ }
            finally { done.Set(); }
        })
        { IsBackground = true, Name = "Calculaator WMI Win32_VideoController" };
        try
        {
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            if (!done.Wait(timeoutMs)) return new List<string>();
        }
        catch (Exception) { return new List<string>(); }
        lock (result) return new List<string>(result);
    }

    private static List<string> QueryWmi()
    {
        var names = new List<string>();
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (type == null) return names;
        object? locator = Activator.CreateInstance(type);
        if (locator == null) return names;
        try
        {
            dynamic services = ((dynamic)locator).ConnectServer(".", @"root\cimv2");
            foreach (dynamic controller in services.ExecQuery("SELECT Name FROM Win32_VideoController"))
            {
                // Omadus loetakse kogumist Properties_ (otsene „controller.Name” hilise sidumisega väärtust ei anna).
                if (controller.Properties_.Item("Name").Value is string name) names.Add(name);
            }
        }
        finally
        {
            if (Marshal.IsComObject(locator)) Marshal.ReleaseComObject(locator);
        }
        return names;
    }

    private static List<string> EnumDisplayAdapters()
    {
        var names = new List<string>();
        try
        {
            for (uint i = 0; i < 16; i++)
            {
                var device = new DISPLAY_DEVICE { cb = (uint)Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (!EnumDisplayDevices(null, i, ref device, 0)) break;
                if (!string.IsNullOrWhiteSpace(device.DeviceString)) names.Add(device.DeviceString);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException or SEHException) { }
        return names;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public uint cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);
}
