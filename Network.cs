using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace DnsSwitch;

public record Server(string Address, ulong Flags = 0, string? Template = null);
public record Endpoint(string Address = "", int Mode = 0, string Template = "", bool Fallback = false)
{
    public Server Parse(bool ipv6)
    {
        var text = Address.Trim();
        if (!IPAddress.TryParse(text, out var ip) ||
            ip.AddressFamily != (ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork) ||
            (!ipv6 && text != ip.ToString()) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
            ip.IsIPv6Multicast || (!ipv6 && ip.GetAddressBytes()[0] >= 224))
            throw new ArgumentException($"請輸入有效的 IPv{(ipv6 ? 6 : 4)} DNS 位址。");
        if (Mode is < 0 or > 2) throw new ArgumentException("請選擇加密方式。");
        string? template = Mode == 2 ? Template.Trim() : null;
        if (Mode == 2 && (!Uri.TryCreate(template, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0))
            throw new ArgumentException("DoH 範本必須是有效的 HTTPS 網址。");
        return new(ip.ToString(), (uint)Mode | (Mode > 0 && Fallback ? 4UL : 0), template);
    }
}
public record Family(bool Enabled, Endpoint Preferred, Endpoint Alternate)
{
    public Server[] Servers(bool ipv6)
    {
        var first = Preferred.Parse(ipv6);
        if (string.IsNullOrWhiteSpace(Alternate.Address)) return [first];
        var second = Alternate.Parse(ipv6);
        if (first.Address == second.Address) throw new ArgumentException("首選與備用 DNS 位址必須不同。");
        return [first, second];
    }
}
public record Profile(Guid Adapter, Family V4, Family V6)
{
    public static Profile Default() => new(Adapters.List().FirstOrDefault()?.Id ?? Guid.Empty,
        new(true, new("8.8.8.8"), new("8.8.4.4")), new(false, new(), new()));
    public Dictionary<Target, Server[]> Desired()
    {
        if (Adapter == Guid.Empty) throw new ArgumentException("請選擇網路介面。");
        if (!V4.Enabled && !V6.Enabled) throw new ArgumentException("請至少開啟一種 IP 版本。");
        var result = new Dictionary<Target, Server[]>();
        if (V4.Enabled) result.Add(new(Adapter, false), V4.Servers(false));
        if (V6.Enabled) result.Add(new(Adapter, true), V6.Servers(true));
        return result;
    }
}
public record Target(Guid Adapter, bool V6);
public record Adapter(Guid Id, string Name, bool Up, bool Gateway, int Index)
{
    public override string ToString() => Up ? Name : Name + "（已中斷）";
}
public static class Adapters
{
    [DllImport("iphlpapi")] static extern uint GetBestInterface(uint dest, out uint index);
    public static Adapter[] List()
    {
        GetBestInterface(0x08080808, out var best);
        var result = new List<Adapter>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel ||
                !Guid.TryParse(nic.Id, out var id)) continue;
            try
            {
                var p = nic.GetIPProperties();
                result.Add(new(id, nic.Name, nic.OperationalStatus == OperationalStatus.Up,
                    p.GatewayAddresses.Count > 0, p.GetIPv4Properties()?.Index ?? -1));
            }
            catch (NetworkInformationException) { result.Add(new(id, nic.Name, false, false, -1)); }
        }
        return result.OrderByDescending(a => a.Up && a.Index == best).ThenByDescending(a => a.Up && a.Gateway)
            .ThenByDescending(a => a.Up).ThenBy(a => a.Name).ToArray();
    }
}
public static class WindowsDns
{
    [StructLayout(LayoutKind.Sequential)]
    struct InterfaceSettings
    {
        public uint Version;
        public ulong Flags;
        public IntPtr Domain, NameServer, SearchList;
        public uint Registration, RegisterAdapter, Llmnr, QueryAdapter;
        public IntPtr ProfileNameServer;
        public uint DisableUnconstrained;
        public IntPtr SupplementalSearchList;
        public uint Count;
        public IntPtr Properties;
        public uint ProfileCount;
        public IntPtr ProfileProperties;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Property { public uint Version, Index, Type; public IntPtr Settings; }
    [StructLayout(LayoutKind.Sequential)]
    struct Doh { public IntPtr Template; public ulong Flags; }
    [DllImport("iphlpapi")] static extern int GetInterfaceDnsSettings(Guid id, ref InterfaceSettings settings);
    [DllImport("iphlpapi")] static extern int SetInterfaceDnsSettings(Guid id, ref InterfaceSettings settings);
    [DllImport("iphlpapi")] static extern void FreeInterfaceDnsSettings(ref InterfaceSettings settings);
    static void Check(int error) { if (error != 0) throw new Win32Exception(error); }

    public static Server[] Read(Target target)
    {
        var native = new InterfaceSettings { Version = 3, Flags = target.V6 ? 1UL : 0 };
        Check(GetInterfaceDnsSettings(target.Adapter, ref native));
        try
        {
            var names = Marshal.PtrToStringUni(native.NameServer) ?? "";
            var servers = names.Split([',', ' ', ';', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => new Server(IPAddress.Parse(s).ToString())).ToArray();
            for (int i = 0; i < native.Count; i++)
            {
                var prop = Marshal.PtrToStructure<Property>(native.Properties + i * Marshal.SizeOf<Property>());
                if (prop.Type != 1 || prop.Version != 1 || prop.Settings == IntPtr.Zero || prop.Index >= servers.Length)
                    throw new NotSupportedException("這個介面使用了無法完整備份的 DNS 屬性。");
                var doh = Marshal.PtrToStructure<Doh>(prop.Settings);
                string? template = Marshal.PtrToStringUni(doh.Template);
                servers[prop.Index] = servers[prop.Index] with { Flags = doh.Flags, Template = string.IsNullOrEmpty(template) ? null : template };
            }
            return servers;
        }
        finally { FreeInterfaceDnsSettings(ref native); }
    }

    public static void Write(Target target, Server[] servers)
    {
        var allocations = new Stack<IntPtr>();
        IntPtr Track(IntPtr p) { allocations.Push(p); return p; }
        try
        {
            var settings = new InterfaceSettings {
                Version = 3, Flags = 0x1002UL | (target.V6 ? 1UL : 0),
                NameServer = Track(Marshal.StringToHGlobalUni(string.Join(",", servers.Select(s => s.Address)))),
                Count = (uint)servers.Length
            };
            if (servers.Length > 0) settings.Properties = Track(Marshal.AllocHGlobal(servers.Length * Marshal.SizeOf<Property>()));
            for (int i = 0; i < servers.Length; i++)
            {
                var s = servers[i];
                var doh = new Doh { Flags = s.Flags, Template = s.Template == null ? IntPtr.Zero : Track(Marshal.StringToHGlobalUni(s.Template)) };
                var p = Track(Marshal.AllocHGlobal(Marshal.SizeOf<Doh>()));
                Marshal.StructureToPtr(doh, p, false);
                Marshal.StructureToPtr(new Property { Version = 1, Type = 1, Index = (uint)i, Settings = p },
                    settings.Properties + i * Marshal.SizeOf<Property>(), false);
            }
            Check(SetInterfaceDnsSettings(target.Adapter, ref settings));
        }
        finally { foreach (var p in allocations) Marshal.FreeHGlobal(p); }
    }
}
