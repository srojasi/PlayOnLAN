using System.Runtime.InteropServices;
using PlayOnLAN.Core;
using Windows.Networking.Connectivity;

namespace PlayOnLAN.Windows;

public sealed record SavedWlanProfile(Guid InterfaceId, string InterfaceDescription, string ProfileName)
{
    public string DisplayName => $"{ProfileName} — {InterfaceDescription} ({InterfaceId})";
}

// Explicit, read-only observation. No profiles, credentials or adapter settings are modified.
public sealed class UpstreamDiscovery
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanInterface
    {
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        public int State;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanProfile
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        public uint Flags;
    }

    // Prefix of MIB_IF_ROW2 through InterfaceAndOperStatusFlags. The native output buffer
    // also has space for the remaining counters, which are not inspected here.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct InterfaceRowPrefix
    {
        public ulong Luid;
        public uint Index;
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Alias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Description;
        public uint PhysicalAddressLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] PhysicalAddress;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] PermanentPhysicalAddress;
        public uint Mtu, Type, TunnelType, MediaType, PhysicalMediumType, AccessType, DirectionType;
        public byte Flags;
    }

#pragma warning disable SYSLIB1054
    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern uint WlanGetProfileList(IntPtr handle, ref Guid id, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
    [DllImport("iphlpapi.dll")] private static extern uint GetIfEntry2(IntPtr row);
#pragma warning restore SYSLIB1054

    public UpstreamObservation Capture()
    {
        var snapshot = CapturePhysical();
        if (snapshot is null) return new(UpstreamAvailability.Unavailable, null);
        string? ssid = snapshot.Availability == UpstreamAvailability.Connected ? TryGetConnectedSsid(snapshot.InterfaceId) : null;
        return new(snapshot.Availability, null, ssid);
    }

    // Interface state alone never establishes the current saved WLAN profile.
    // Connected snapshots intentionally have a null profile, so the existing
    // transition controller will not disconnect or guess a restoration profile.
    internal WlanSnapshot? CapturePhysical(Guid? selectedInterface = null)
    {
        var candidates = new List<WlanSnapshot>();
        IntPtr handle = IntPtr.Zero, list = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0 || WlanEnumInterfaces(handle, IntPtr.Zero, out list) != 0)
                return null;
            if (list == IntPtr.Zero) return null;
            int count = Marshal.ReadInt32(list);
            if (count is < 0 or > 256) return null;
            int size = Marshal.SizeOf<WlanInterface>();
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WlanInterface>(IntPtr.Add(list, 8 + i * size));
                bool? physical = IsHardwareInterface(info.Id);
                if (physical is null) return null;
                if (!physical.Value) continue;
                candidates.Add(UpstreamInterpretation.FromInterfaceState(info.Id, info.State));
            }
            if (selectedInterface is not null)
                return UpstreamInterpretation.SelectPhysical(candidates, selectedInterface.Value);
            return UpstreamInterpretation.SelectPhysical(candidates);
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
        finally
        {
            if (list != IntPtr.Zero) WlanFreeMemory(list);
            if (handle != IntPtr.Zero)
            {
                try { if (WlanCloseHandle(handle, IntPtr.Zero) != 0) throw new UpstreamCleanupException(); }
                catch (DllNotFoundException) { throw new UpstreamCleanupException(); }
                catch (EntryPointNotFoundException) { throw new UpstreamCleanupException(); }
            }
        }
    }

    // Saved profile names are not association identities. This explicit, read-only
    // inventory never calls WlanGetProfile and never reads stored credentials.
    public IReadOnlyList<SavedWlanProfile> GetSavedProfiles()
    {
        var result = new List<SavedWlanProfile>();
        IntPtr handle = IntPtr.Zero, interfaces = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0 || WlanEnumInterfaces(handle, IntPtr.Zero, out interfaces) != 0 || interfaces == IntPtr.Zero)
                throw new InvalidOperationException("WLAN interface enumeration unavailable.");
            int count = Marshal.ReadInt32(interfaces);
            if (count is < 0 or > 256) throw new InvalidOperationException("Invalid WLAN interface list.");
            int size = Marshal.SizeOf<WlanInterface>();
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WlanInterface>(IntPtr.Add(interfaces, 8 + i * size));
                bool? physical = IsHardwareInterface(info.Id);
                if (physical is null) throw new InvalidOperationException("WLAN interface identity unavailable.");
                if (!physical.Value) continue;
                foreach (string name in ReadProfileNames(handle, info.Id)) result.Add(new(info.Id, info.Description, name));
            }
            return result;
        }
        finally
        {
            if (interfaces != IntPtr.Zero) WlanFreeMemory(interfaces);
            if (handle != IntPtr.Zero && WlanCloseHandle(handle, IntPtr.Zero) != 0) throw new UpstreamCleanupException();
        }
    }

    internal static bool HasSavedProfile(IntPtr handle, Guid id, string name) =>
        ReadProfileNames(handle, id).Count(value => string.Equals(value, name, StringComparison.Ordinal)) == 1;

    private static IReadOnlyList<string> ReadProfileNames(IntPtr handle, Guid id)
    {
        IntPtr list = IntPtr.Zero;
        try
        {
            if (WlanGetProfileList(handle, ref id, IntPtr.Zero, out list) != 0 || list == IntPtr.Zero)
                throw new InvalidOperationException("Saved WLAN profiles unavailable.");
            int count = Marshal.ReadInt32(list);
            if (count is < 0 or > 4096) throw new InvalidOperationException("Invalid WLAN profile list.");
            int size = Marshal.SizeOf<WlanProfile>();
            var names = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                string name = Marshal.PtrToStructure<WlanProfile>(IntPtr.Add(list, 8 + i * size)).Name;
                if (!string.IsNullOrEmpty(name)) names.Add(name);
            }
            return names;
        }
        finally { if (list != IntPtr.Zero) WlanFreeMemory(list); }
    }

    // Optional display only. Never use a WinRT profile name or SSID as a
    // WlanConnect profile identity: the APIs do not establish that equivalence.
    private static string? TryGetConnectedSsid(Guid interfaceId)
    {
        return UpstreamInterpretation.ReadOptionalSsid(() =>
        {
            var profiles = NetworkInformation.GetConnectionProfiles().ToArray();
            var candidates = profiles.Select(profile => new ConnectionProfileCandidate(
                profile.NetworkAdapter?.NetworkAdapterId ?? Guid.Empty, profile.IsWlanConnectionProfile,
                profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)).ToArray();
            int? match = UpstreamInterpretation.SelectConnectedProfile(interfaceId, candidates);
            return match is null ? null : profiles[match.Value].WlanConnectionProfileDetails?.GetConnectedSsid();
        });
    }

    // The containing native structure must already be checked for offset + 512 bytes.
    internal static string? ReadFixedProfile(IntPtr buffer, int offset)
    {
        string? value = Marshal.PtrToStringUni(IntPtr.Add(buffer, offset), 256);
        if (value is null) return null;
        int end = value.IndexOf('\0');
        return end < 0 ? null : value[..end];
    }

    private static bool? IsHardwareInterface(Guid id)
    {
        // MIB_IF_ROW2 is smaller than 4096 bytes; the excess is not read.
        IntPtr row = Marshal.AllocHGlobal(4096);
        try
        {
            Marshal.Copy(new byte[4096], 0, row, 4096);
            Marshal.StructureToPtr(id, IntPtr.Add(row, Marshal.OffsetOf<InterfaceRowPrefix>(nameof(InterfaceRowPrefix.Id)).ToInt32()), false);
            if (GetIfEntry2(row) != 0) return null;
            byte flags = Marshal.ReadByte(row, Marshal.OffsetOf<InterfaceRowPrefix>(nameof(InterfaceRowPrefix.Flags)).ToInt32());
            return (flags & 1) != 0;
        }
        finally { Marshal.FreeHGlobal(row); }
    }
}
