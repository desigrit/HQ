using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace HQ;

public record Metrics(double Cpu, double Gpu, double Vram, double Down, double Up, string Adapter, double Capacity = 48)
{
    public DateTimeOffset At { get; init; } = DateTimeOffset.UtcNow;
    public double MemoryLoad => Capacity > 0 ? Math.Clamp(Vram * 100 / Capacity, 0, 100) : double.NaN;
    public string MemoryLabel => double.IsFinite(Vram) ? FormattableString.Invariant($"{Vram:0.0} G") : "N/A";
}

public sealed class Sampler : IDisposable
{
    [DllImport("kernel32.dll")]
    static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    ulong _total, _idle;
    long _tick;
    readonly Dictionary<string, (long Down, long Up)> _bytes = new();
    GpuSample? _gpu;

    public Metrics Read()
    {
        var now = Stopwatch.GetTimestamp();
        double seconds = Stopwatch.GetElapsedTime(_tick, now).TotalSeconds;
        _tick = now;
        double cpu = double.NaN, down = double.NaN, up = double.NaN;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            ulong total = kernel + user;
            if (seconds is > 0 and < 5 && _total > 0 && total > _total && idle >= _idle)
                cpu = Math.Clamp(100 - 100d * (idle - _idle) / (total - _total), 0, 100);
            (_total, _idle) = (total, idle);
        }
        var active = new HashSet<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                if (nic.GetIPProperties().GatewayAddresses.Count == 0) continue;
                var n = nic.GetIPStatistics();
                active.Add(nic.Id);
                if (_bytes.TryGetValue(nic.Id, out var old) && seconds is > 0 and < 5 &&
                    n.BytesReceived >= old.Down && n.BytesSent >= old.Up)
                {
                    double d = (n.BytesReceived - old.Down) * 8e-6 / seconds, u = (n.BytesSent - old.Up) * 8e-6 / seconds;
                    // Avoid counting the same traffic twice on a virtual and physical route.
                    if (double.IsNaN(down) || d + u > down + up) (down, up) = (d, u);
                }
                _bytes[nic.Id] = (n.BytesReceived, n.BytesSent);
            }
            catch (NetworkInformationException) { }
        }
        foreach (string id in _bytes.Keys.Except(active).ToArray()) _bytes.Remove(id);
        _gpu ??= new GpuSample();
        if (_gpu.Stale) { _gpu.Dispose(); _gpu = new GpuSample(); }
        var (g, v) = _gpu.Read();
        return new(cpu, g, v, down, up, _gpu.Id, _gpu.Capacity);
    }
    public void Dispose() => _gpu?.Dispose();
}

// DXCore identifies the actual display adapter. PDH reports one GPU engine instance per process.
internal sealed unsafe class GpuSample : IDisposable
{
    [DllImport("dxcore.dll")] static extern int DXCoreCreateAdapterFactory(in Guid id, out nint factory);
    [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(nint src, nuint tag, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(nint query, string name, nuint tag, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bytes, out uint count, nint data);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);
    nint _device, _query, _load, _memory, _list;
    ulong _capacity;
    const double GiB = 1L << 30;
    public double Capacity => Math.Ceiling(_capacity / GiB);
    public string Id { get; private set; } = "";
    static nint Slot(nint obj, int i) => (*(nint**)obj)[i];
    public bool Stale => _list != 0 && ((delegate* unmanaged[Stdcall]<nint, byte>)Slot(_list, 5))(_list) != 0;
    static T Property<T>(nint adapter, int property) where T : unmanaged
    {
        T value = default;
        var get = (delegate* unmanaged[Stdcall]<nint, int, nuint, void*, int>)Slot(adapter, 6);
        return get(adapter, property, (nuint)sizeof(T), &value) >= 0 ? value : default;
    }
    public GpuSample()
    {
        try
        {
            if (DXCoreCreateAdapterFactory(new Guid("78ee5945-c36e-4b13-a669-005dd11c0f06"), out var factory) < 0) return;
            try
            {
                Guid attribute = new("8c47866b-7583-450d-f0f0-6bada895af4b"), listId = new("526c7776-40e9-459b-b711-f32ad76dfc28");
                nint list;
                var create = (delegate* unmanaged[Stdcall]<nint, uint, Guid*, Guid*, nint*, int>)Slot(factory, 3);
                if (create(factory, 1, &attribute, &listId, &list) < 0) return;
                _list = list;
                var get = (delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)Slot(list, 3);
                var count = ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(list, 4))(list);
                Guid iid = new("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e");
                for (uint i = 0; i < count; i++)
                {
                    nint d;
                    if (get(list, i, &iid, &d) < 0) continue;
                    ulong size = Property<ulong>(d, 7);
                    if (Property<byte>(d, 11) == 0 || (_device != 0 && _capacity >= size)) { Marshal.Release(d); continue; }
                    if (_device != 0) Marshal.Release(_device);
                    _device = d; _capacity = size;
                    ulong luid = Property<ulong>(d, 0);
                    Id = $"luid_0x{luid >> 32:x8}_0x{(uint)luid:x8}_phys_0";
                }
            }
            finally { Marshal.Release(factory); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        if (_device == 0 || PdhOpenQueryW(0, 0, out _query) != 0) return;
        PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _load);
        PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", 0, out _memory);
        PdhCollectQueryData(_query);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Entry { public nint Name; public uint Status; public double Value; }
    Dictionary<string, double> Counters(nint counter)
    {
        Dictionary<string, double> values = new();
        uint bytes = 0;
        if (counter == 0) return values;
        PdhGetFormattedCounterArrayW(counter, 0x200, ref bytes, out _, 0);
        if (bytes is 0 or > 33554432) return values;
        nint data = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, 0x200, ref bytes, out var count, data) != 0) return values;
            for (int i = 0; i < count; i++)
            {
                Entry e = ((Entry*)data)[i];
                if (e.Status > 1) continue;
                var name = Marshal.PtrToStringUni(e.Name) ?? "";
                int at = name.IndexOf(Id, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                string engine = name[at..].Split('#')[0];
                values[engine] = values.GetValueOrDefault(engine) + e.Value;
            }
        }
        finally { Marshal.FreeHGlobal(data); }
        return values;
    }
    public (double, double) Read()
    {
        if (_device == 0) return (double.NaN, double.NaN);
        double gpu = double.NaN, mem = double.NaN;
        if (_query != 0 && PdhCollectQueryData(_query) == 0)
        {
            gpu = Counters(_load).Values.DefaultIfEmpty(double.NaN).Max();
            mem = Counters(_memory).Values.DefaultIfEmpty(double.NaN).Max();
        }
        // DXCoreMemoryQueryInput { physicalAdapterIndex=0, Dedicated=0 }.
        ulong input = 0;
        ulong* usage = stackalloc ulong[2];
        var query = (delegate* unmanaged[Stdcall]<nint, int, nuint, void*, nuint, void*, int>)Slot(_device, 9);
        if (_capacity > 0 && query(_device, 2, 8, &input, 16, usage) >= 0) mem = usage[1];
        return (Math.Clamp(gpu, 0, 100), _capacity > 0 ? Math.Clamp(mem, 0, _capacity) / GiB : double.NaN);
    }
    public void Dispose()
    {
        if (_query != 0) PdhCloseQuery(_query);
        if (_device != 0) Marshal.Release(_device);
        if (_list != 0) Marshal.Release(_list);
        _query = _device = _list = 0;
    }
}
