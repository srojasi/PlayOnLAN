using System.Runtime.InteropServices;
using PlayOnLAN.Core;

namespace PlayOnLAN.Windows;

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
    [DllImport("wlanapi.dll")] private static extern uint WlanQueryInterface(IntPtr handle, ref Guid id, int opcode, IntPtr reserved, out uint size, out IntPtr data, out int valueType);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
    [DllImport("iphlpapi.dll")] private static extern uint GetIfEntry2(IntPtr row);
#pragma warning restore SYSLIB1054

    public UpstreamObservation Capture()
    {
        var snapshot = CapturePhysical();
        return snapshot is null ? new(UpstreamAvailability.Unavailable, null) : new(snapshot.Availability, snapshot.Profile);
    }

    // A transition is permitted only with exactly one identifiable physical WLAN
    // interface. Multiple interfaces can be reported offline without selecting one.
    internal WlanSnapshot? CapturePhysical()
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
                if (info.State == 4) { candidates.Add(new(info.Id, UpstreamAvailability.Offline, null)); continue; }
                if (info.State != 1) { candidates.Add(new(info.Id, UpstreamAvailability.Unavailable, null)); continue; }
                Guid id = info.Id;
                IntPtr data = IntPtr.Zero;
                try
                {
                    uint result = WlanQueryInterface(handle, ref id, 7, IntPtr.Zero, out uint bytes, out data, out _);
                    if (result != 0 || data == IntPtr.Zero || bytes < 560 || Marshal.ReadInt32(data, 0) != 1 || Marshal.ReadInt32(data, 4) != 0 || Marshal.ReadInt32(data, 556) != 1)
                    {
                        candidates.Add(new(info.Id, UpstreamAvailability.Unavailable, null));
                        continue;
                    }
                    string? profile = ReadFixedProfile(data, 8);
                    candidates.Add(new(info.Id, string.IsNullOrWhiteSpace(profile) ? UpstreamAvailability.Unavailable : UpstreamAvailability.Connected, profile));
                }
                finally { if (data != IntPtr.Zero) WlanFreeMemory(data); }
            }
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
