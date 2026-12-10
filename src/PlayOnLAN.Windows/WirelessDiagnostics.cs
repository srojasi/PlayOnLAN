using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using PlayOnLAN.Core;

namespace PlayOnLAN.Windows;

// Explicit refresh only: no scans, changes, timers or persistent native handles.
public sealed class WirelessDiagnostics
{
    public WirelessSnapshot Capture(IReadOnlyList<string> sessionEndpoints, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var candidates = new List<InterfaceCandidate>();
        ObservationState interfaceState = ObservationState.Unavailable;
        bool incomplete = false;
        try
        {
            foreach (var item in NetworkInterface.GetAllNetworkInterfaces())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var addresses = item.GetIPProperties().UnicastAddresses.Select(x => x.Address).ToArray();
                    long speed;
                    try { speed = item.Speed; } catch (NetworkInformationException) { speed = 0; }
                    candidates.Add(new(item.Id, item.Name, item.Description, addresses, speed));
                }
                catch (NetworkInformationException error)
                {
                    incomplete = true;
                    interfaceState = error.NativeErrorCode == 5 ? ObservationState.AccessDenied : ObservationState.Unknown;
                }
                catch (UnauthorizedAccessException) { incomplete = true; interfaceState = ObservationState.AccessDenied; }
            }
        }
        catch (UnauthorizedAccessException) { incomplete = true; interfaceState = ObservationState.AccessDenied; }
        catch (NetworkInformationException error) { incomplete = true; interfaceState = error.NativeErrorCode == 5 ? ObservationState.AccessDenied : ObservationState.Unknown; }
        var selected = incomplete ? null : WirelessInterpretation.SelectSessionInterface(sessionEndpoints, candidates);
        string source = "WinRT local endpoint + NetworkInterface unicast addresses (unique match)";
        Observation<string> sessionInterface = selected is null ? Observation<string>.Create(interfaceState, null, source) : Observation<string>.Create(ObservationState.Observed, selected.Name + " - " + selected.Description, source);
        Observation<string> sessionId = selected is null ? Observation<string>.Create(interfaceState, null, source) : Observation<string>.Create(ObservationState.Observed, selected.Id, source);
        Observation<string> rate = selected is not null && selected.SpeedBitsPerSecond > 0
            ? Observation<string>.Create(ObservationState.Observed, WirelessInterpretation.FormatLinkRate(selected.SpeedBitsPerSecond), "NetworkInterface.Speed (interface nominal speed; not throughput or negotiated peer rate)")
            : Observation<string>.Create(interfaceState, null, "NetworkInterface.Speed");
        var inventory = WlanInventory.Read(cancellationToken);
        Observation<string> unknown = Observation<string>.Create(ObservationState.Unknown, null, "No documented proof of GO-specific value");
        return new(sessionInterface, sessionId, rate, unknown, unknown, unknown, unknown, unknown, unknown, unknown,
            unknown, unknown, unknown, unknown, inventory.Status, inventory.Interfaces);
    }
}

internal static class WlanInventory
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanInterface
    {
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        public int State;
    }
#pragma warning disable SYSLIB1054 // The fixed Windows WLAN structures are explicitly marshalled here.
    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern uint WlanGetInterfaceCapability(IntPtr handle, ref Guid id, IntPtr reserved, out IntPtr capability);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
#pragma warning restore SYSLIB1054
    public static (Observation<string> Status, IReadOnlyList<WirelessCapability> Interfaces) Read(CancellationToken cancellationToken)
    {
        const string source = "WlanEnumInterfaces / WlanGetInterfaceCapability";
        var items = new List<WirelessCapability>();
        IntPtr handle = IntPtr.Zero, list = IntPtr.Zero;
        try
        {
            uint code = WlanOpenHandle(2, IntPtr.Zero, out _, out handle);
            if (code != 0) return (Observation<string>.Create(WirelessInterpretation.FromWindowsError(code), null, source), items);
            code = WlanEnumInterfaces(handle, IntPtr.Zero, out list);
            if (code != 0) return (Observation<string>.Create(WirelessInterpretation.FromWindowsError(code), null, source), items);
            int count = Marshal.ReadInt32(list);
            if (count is < 0 or > 256) return (Observation<string>.Create(ObservationState.Unknown, null, source), items);
            int size = Marshal.SizeOf<WlanInterface>();
            for (int i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = Marshal.PtrToStructure<WlanInterface>(IntPtr.Add(list, 8 + i * size));
                Guid id = info.Id;
                IntPtr capability = IntPtr.Zero;
                try
                {
                    code = WlanGetInterfaceCapability(handle, ref id, IntPtr.Zero, out capability);
                    Observation<string> phys;
                    if (code != 0) phys = Observation<string>.Create(WirelessInterpretation.FromWindowsError(code), null, source);
                    else
                    {
                        int num = Marshal.ReadInt32(capability, 16);
                        if (num is < 0 or > 64) phys = Observation<string>.Create(ObservationState.Unknown, null, source);
                        else if (num == 0) phys = Observation<string>.Create(ObservationState.Unavailable, null, source);
                        else phys = Observation<string>.Create(ObservationState.Observed, string.Join(", ", Enumerable.Range(0, num).Select(n => WirelessInterpretation.DescribePhy(Marshal.ReadInt32(capability, 20 + 4 * n)))), source);
                    }
                    items.Add(new(id.ToString("D"), info.Description, phys));
                }
                finally { if (capability != IntPtr.Zero) WlanFreeMemory(capability); }
            }
            return (Observation<string>.Create(ObservationState.Observed, $"{items.Count} WLAN interface(s)", source), items);
        }
        catch (DllNotFoundException) { return (Observation<string>.Create(ObservationState.Unsupported, null, source), items); }
        catch (EntryPointNotFoundException) { return (Observation<string>.Create(ObservationState.Unsupported, null, source), items); }
        finally
        {
            if (list != IntPtr.Zero) WlanFreeMemory(list);
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
    }
}
