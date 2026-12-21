using System.Runtime.InteropServices;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace HQ;

internal record Output(string Id, string Name, bool Active);
internal record Charge(string Id, string Name, int Level);

internal static class Peripherals
{
    public static async Task<Output[]> Outputs()
    {
        var endpoints = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
        if (endpoints.Count == 0) return [];
        string active;
        try { active = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default); }
        catch (COMException) { active = ""; }
        return endpoints.Where(e => e.IsEnabled && !string.IsNullOrEmpty(e.Name))
            .Select(e => new Output(e.Id, e.Name, e.Id.Equals(active, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(e => e.Active).ThenBy(e => e.Name).ToArray();
    }

    // WinRT supplies the render interface path. The policy client takes the inner MMDevice ID.
    internal static string EndpointId(string path)
    {
        int start = path.IndexOf("{0.0.0.", StringComparison.OrdinalIgnoreCase);
        int brace = start < 0 ? -1 : path.IndexOf("}.{", start, StringComparison.Ordinal);
        if (brace < 0 || brace + 40 > path.Length ||
            !Guid.TryParseExact(path.AsSpan(brace + 2, 38), "B", out _))
            throw new ArgumentException("Unknown playback device format.");
        return path[start..(brace + 40)];
    }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string device, int role);
    }

    public static void Select(string path)
    {
        string id = EndpointId(path);
        var type = Type.GetTypeFromCLSID(new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9"), true)!;
        var policy = (IPolicyConfig)Activator.CreateInstance(type)!;
        try
        {
            // Change playback only. Leave the dedicated communications device alone.
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, 0));
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, 1));
        }
        finally { Marshal.ReleaseComObject(policy); }
    }

    const string Battery = "System.Devices.BatteryLife", Bluetooth = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2",
        Container = "System.Devices.ContainerId", Connected = "System.Devices.Connected";
    internal static int? Percent(object? raw) => raw != null && int.TryParse(raw.ToString(), out var n) && n is >= 0 and <= 100 ? n : null;
    internal static Charge[] Unique(IEnumerable<Charge> devices) => devices
        .Where(d => d.Level is >= 0 and <= 100 && !string.IsNullOrWhiteSpace(d.Name))
        .GroupBy(d => d.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.MinBy(d => d.Level)!)
        .OrderBy(d => d.Level).ThenBy(d => d.Name).ToArray();

    public static async Task<Charge[]> Batteries()
    {
        // Some drivers publish charge on the device container, others only on a child Bluetooth node.
        var found = new List<Charge>();
        var containers = new Dictionary<string, (string Name, bool Connected)>(StringComparer.OrdinalIgnoreCase);
        static string Key(string value) => value.Trim('{', '}');
        static object? Property(DeviceInformation d, string name) => d.Properties.TryGetValue(name, out var v) ? v : null;
        void Add(DeviceInformation d, string id, string name)
        {
            if (string.IsNullOrEmpty(id) || id.Equals("00000000-0000-0000-ffff-ffffffffffff", StringComparison.OrdinalIgnoreCase)) return;
            int? level = Percent(Property(d, Bluetooth)) ?? Percent(Property(d, Battery));
            if (level.HasValue) found.Add(new(id, name, level.Value));
        }
        try
        {
            var all = await DeviceInformation.FindAllAsync("", [Battery, Bluetooth, Connected], DeviceInformationKind.DeviceContainer);
            foreach (var d in all)
            {
                string id = Key(d.Id);
                bool online = Property(d, Connected) is not false;
                containers[id] = (d.Name, online);
                if (online) Add(d, id, d.Name);
            }
        }
        catch (Exception e) when (e is COMException or ArgumentException or UnauthorizedAccessException) { }
        try
        {
            var devices = await DeviceInformation.FindAllAsync("System.Devices.Present:=System.StructuredQueryType.Boolean#True",
                [Container, Battery, Bluetooth], DeviceInformationKind.Device);
            foreach (var d in devices)
            {
                string id = Key(Property(d, Container)?.ToString() ?? d.Id);
                if (containers.TryGetValue(id, out var parent) && !parent.Connected) continue;
                Add(d, id, string.IsNullOrWhiteSpace(parent.Name) ? d.Name : parent.Name);
            }
        }
        catch (Exception e) when (found.Count > 0 && e is COMException or ArgumentException or UnauthorizedAccessException) { }
        return Unique(found);
    }
}
