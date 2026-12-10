using System.ComponentModel;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using PlayOnLAN.Core;

namespace PlayOnLAN.Windows;

// Construct only for an explicitly selected real Dedicated Gaming session.
// Notification callbacks do not call WLAN APIs or block on the UI.
public sealed class NativeWlanTransitionTransport : IWlanTransitionTransport
{
    // If both native unregister and close fail, Windows may still invoke the
    // callback. Keep its delegate alive until process exit and report recovery.
    private static readonly ConcurrentBag<NativeWlanTransitionTransport> FailedCleanup = new();
    [StructLayout(LayoutKind.Sequential)]
    private struct NotificationData
    {
        public uint Source, Code;
        public Guid InterfaceId;
        public uint DataSize;
        public IntPtr Data;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ConnectionParameters
    {
        public int Mode;
        [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
        public IntPtr Ssid, DesiredBssidList;
        public int BssType;
        public uint Flags;
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void NotificationCallback(ref NotificationData data, IntPtr context);

#pragma warning disable SYSLIB1054
    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanRegisterNotification(IntPtr handle, uint source, [MarshalAs(UnmanagedType.Bool)] bool ignoreDuplicates, NotificationCallback? callback, IntPtr context, IntPtr reserved, out uint previousSource);
    [DllImport("wlanapi.dll")] private static extern uint WlanDisconnect(IntPtr handle, ref Guid id, IntPtr reserved);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] private static extern uint WlanConnect(IntPtr handle, ref Guid id, ref ConnectionParameters parameters, IntPtr reserved);
#pragma warning restore SYSLIB1054

    private readonly NotificationCallback callback;
    private IntPtr handle;
    private int closed;
    private readonly Guid? selectedInterface;
    public event Action<Guid, WlanEventKind, string?>? Changed;

    public NativeWlanTransitionTransport(Guid? selectedInterface = null)
    {
        this.selectedInterface = selectedInterface;
        callback = OnNotification;
        uint error = WlanOpenHandle(2, IntPtr.Zero, out _, out handle);
        if (error != 0) throw new Win32Exception((int)error);
        try
        {
            error = WlanRegisterNotification(handle, 8, false, callback, IntPtr.Zero, IntPtr.Zero, out _);
            if (error != 0) throw new Win32Exception((int)error);
        }
        catch
        {
            uint close = uint.MaxValue;
            try { close = WlanCloseHandle(handle, IntPtr.Zero); }
            finally
            {
                if (close != 0) FailedCleanup.Add(this);
                else handle = IntPtr.Zero;
                GC.KeepAlive(callback);
            }
            throw;
        }
    }
    private void OnNotification(ref NotificationData data, IntPtr context)
    {
        if (data.Source != 8) return;
        // Ignore scan chatter; connection, interface and profile changes affect ownership.
        if (data.Code is not (9 or 10 or 11 or 13 or 14 or 15 or 16 or 20 or 21)) return;
        WlanEventKind kind;
        string? profile = null;
        try
        {
            kind = ClassifyNotification(data.Code, data.Data, data.DataSize);
            if (kind is WlanEventKind.ConnectionCompleted or WlanEventKind.Disconnected && data.Data != IntPtr.Zero && data.DataSize >= 516)
                profile = UpstreamDiscovery.ReadFixedProfile(data.Data, 4);
        }
        catch { kind = WlanEventKind.ConnectionFailed; }
        try { Changed?.Invoke(data.InterfaceId, kind, profile); } catch { }
    }
    private static WlanEventKind ClassifyNotification(uint code, IntPtr data, uint dataSize)
    {
        return code switch
        {
            9 => WlanEventKind.ConnectionStarted,
            // WLAN_CONNECTION_NOTIFICATION_DATA.wlanReasonCode is at offset 560.
            // A missing payload cannot establish a successful connection.
            10 => data != IntPtr.Zero && dataSize >= 564 && Marshal.ReadInt32(data, 560) == 0 ? WlanEventKind.ConnectionCompleted : WlanEventKind.ConnectionFailed,
            // One connection can contain several failed attempts before completion.
            11 => WlanEventKind.ConnectionAttemptFailed,
            14 => WlanEventKind.InterfaceRemoved,
            15 or 16 => WlanEventKind.ProfileChanged,
            21 => WlanEventKind.Disconnected,
            _ => WlanEventKind.Other
        };
    }
    public WlanSnapshot? Capture()
    {
        var snapshot = new UpstreamDiscovery().CapturePhysical(selectedInterface);
        return snapshot;
    }
    public bool HasProfile(Guid interfaceId, string profile) => selectedInterface == interfaceId && UpstreamDiscovery.HasSavedProfile(handle, interfaceId, profile);
    public bool Disconnect(Guid interfaceId) => WlanDisconnect(handle, ref interfaceId, IntPtr.Zero) == 0;
    public bool Connect(Guid interfaceId, string profile)
    {
        var parameters = new ConnectionParameters { Mode = 0, Profile = profile, BssType = 1 };
        return WlanConnect(handle, ref interfaceId, ref parameters, IntPtr.Zero) == 0;
    }
    public Task CloseAsync() => Task.Run(() =>
    {
        if (Interlocked.Exchange(ref closed, 1) != 0) return;
        uint unregister = uint.MaxValue, close = uint.MaxValue;
        try { unregister = WlanRegisterNotification(handle, 0, false, null, IntPtr.Zero, IntPtr.Zero, out _); }
        finally
        {
            try { close = WlanCloseHandle(handle, IntPtr.Zero); }
            finally
            {
                if (unregister != 0 && close != 0) FailedCleanup.Add(this);
                if (close == 0) handle = IntPtr.Zero;
                GC.KeepAlive(callback);
            }
        }
        if (unregister != 0 || close != 0) throw new Win32Exception((int)(unregister != 0 ? unregister : close));
    });
}
