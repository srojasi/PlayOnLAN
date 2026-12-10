using System.Diagnostics;
using System.Runtime.InteropServices;
using PlayOnLAN.Core;

namespace PlayOnLAN.Windows;

public sealed record StreamingHostSnapshot(IReadOnlyList<HostStatus> Hosts, string SharedServiceState, bool OtherNamedProcessRunning = false, IReadOnlyList<DeclaredRunningHost>? DeclaredRunningHosts = null);

public sealed class StreamingHostDiscovery
{
    // No network access, filesystem search, host launch or process monitoring is performed.
    public StreamingHostSnapshot Capture()
    {
        var paths = new List<string?>();
        foreach (string name in new[] { "sunshine", "apollo" })
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch { paths.Add(null); continue; }
            foreach (var process in processes)
            {
                try { paths.Add(process.MainModule?.FileName); }
                catch { paths.Add(null); }
                finally { process.Dispose(); }
            }
        }
        var declared = new List<DeclaredRunningHost>();
        foreach (string path in paths.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!IsLocalNonReparsePath(path)) continue;
                var info = FileVersionInfo.GetVersionInfo(path);
                if (StreamingHostInterpretation.DeclaredProduct(info.ProductName) is { } kind)
                {
                    var observation = new DeclaredRunningHost(kind, info.FileVersion);
                    if (!declared.Contains(observation)) declared.Add(observation);
                }
            }
            catch { /* A running process may exit or deny access during refresh. */ }
        }
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrWhiteSpace(programFiles) || !Path.IsPathFullyQualified(programFiles))
            return new(new[] { new HostStatus(HostKind.Apollo, HostPresence.IdentityUnavailable, null), new HostStatus(HostKind.Sunshine, HostPresence.IdentityUnavailable, null) }, ReadSharedService(), false, declared);
        var hosts = new List<HostStatus>();
        var expectedPaths = new List<string>();
        foreach (var item in new[] { (HostKind.Apollo, "Apollo"), (HostKind.Sunshine, "Sunshine") })
        {
            string path = Path.Combine(programFiles, item.Item2, "Sunshine.exe");
            expectedPaths.Add(path);
            bool exists = IsLocalNonReparsePath(path);
            string? version = null;
            if (exists) { try { version = FileVersionInfo.GetVersionInfo(path).FileVersion; } catch { } }
            hosts.Add(StreamingHostInterpretation.Interpret(new(item.Item1, path, exists, version, paths)));
        }
        return new(hosts, ReadSharedService(), StreamingHostInterpretation.HasUnmatchedProcess(paths, expectedPaths), declared);
    }

    // Do not open a remote executable or traverse a link while collecting metadata.
    private static bool IsLocalNonReparsePath(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path)) return false;
            string? root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType != DriveType.Fixed) return false;
            string current = root;
            foreach (string part in path[root.Length..].Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part is "." or "..") return false;
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }
        catch { return false; }
    }
#pragma warning disable SYSLIB1054
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenService(IntPtr manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);
    [DllImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseServiceHandle(IntPtr handle);
#pragma warning restore SYSLIB1054
    [StructLayout(LayoutKind.Sequential)] private struct ServiceStatus
    {
        public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint;
    }
    private static string ReadSharedService()
    {
        IntPtr manager = OpenSCManager(null, null, 1);
        if (manager == IntPtr.Zero) return "Unknown";
        try
        {
            IntPtr service = OpenService(manager, "SunshineService", 4);
            if (service == IntPtr.Zero) return Marshal.GetLastWin32Error() == 1060 ? "Not detected" : "Unknown";
            try { return QueryServiceStatus(service, out var status) ? status.CurrentState switch { 1 => "Stopped", 4 => "Running", _ => "Changing" } : "Unknown"; }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }
}
