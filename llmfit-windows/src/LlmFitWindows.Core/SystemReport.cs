using System.Globalization;
using System.Runtime.InteropServices;
using LlmFitWindows.Core.Settings;
using Microsoft.Win32;

namespace LlmFitWindows.Core;

/// <summary>Plain facts about this PC and the app added above the copied doctor report: Windows name, version and
/// build, the PC's and the app's processor type, and whether the app runs from the Store package. Never a user name,
/// computer name or full path.</summary>
public sealed record DoctorReportInfo(string WindowsLine, string ProcessorLine)
{
    public const ushort ImageFileMachineUnknown = 0x0000;
    public const ushort ImageFileMachineI386 = 0x014C;
    public const ushort ImageFileMachineArm = 0x01C4;
    public const ushort ImageFileMachineAmd64 = 0x8664;
    public const ushort ImageFileMachineArm64 = 0xAA64;

    private const string CurrentVersionKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    public static DoctorReportInfo Capture()
    {
        var windows = DescribeWindows(
            ReadRegistry("ProductName"),
            ReadRegistry("DisplayVersion") ?? ReadRegistry("ReleaseId"),
            ReadRegistry("CurrentBuildNumber") ?? ReadRegistry("CurrentBuild"));
        var processor = IsWow64Process2(GetCurrentProcess(), out var processMachine, out var nativeMachine)
            ? DescribeProcessor(processMachine, nativeMachine, StorePackage.IsPackaged)
            : DescribeProcessorFallback(StorePackage.IsPackaged);
        return new DoctorReportInfo(windows, processor);
    }

    /// <summary>The Windows line, for example "Windows 11, version 25H2, build 26200". Windows 11 still writes
    /// "Windows 10" in the registry's ProductName, so the build number decides the name.</summary>
    public static string DescribeWindows(string? productName, string? displayVersion, string? buildNumber)
    {
        var buildText = (buildNumber ?? "").Trim();
        var hasBuild = int.TryParse(buildText, NumberStyles.None, CultureInfo.InvariantCulture, out var build);
        var name = WindowsName(productName, hasBuild ? build : null);
        var version = string.IsNullOrWhiteSpace(displayVersion) ? null : displayVersion.Trim();
        if (version is not null)
            return hasBuild ? $"{name}, version {version}, build {build}" : $"{name}, version {version}";
        return hasBuild ? $"{name}, build {build}" : name;
    }

    /// <summary>The processor line, for example "Processor: x64 PC, x64 app, plain app folder" or on an ARM64 PC
    /// running the emulated x64 app "Processor: ARM64 PC, x64 app, from the Microsoft Store package". Uses the
    /// values from IsWow64Process2, because RuntimeInformation.OSArchitecture can say x64 under emulation.</summary>
    public static string DescribeProcessor(ushort processMachine, ushort nativeMachine, bool isPackaged)
    {
        var pc = MachineName(nativeMachine) ?? "unknown";
        var app = MachineName(processMachine == ImageFileMachineUnknown ? nativeMachine : processMachine) ?? "unknown";
        return $"Processor: {pc} PC, {app} app, {PackagePhrase(isPackaged)}";
    }

    private static string DescribeProcessorFallback(bool isPackaged) =>
        $"Processor: {ArchitectureName(RuntimeInformation.OSArchitecture)} PC, {ArchitectureName(RuntimeInformation.ProcessArchitecture)} app, {PackagePhrase(isPackaged)}";

    private static string PackagePhrase(bool isPackaged) =>
        isPackaged ? "from the Microsoft Store package" : "plain app folder";

    private static string WindowsName(string? productName, int? build)
    {
        var product = productName?.Trim() ?? "";
        if (product.StartsWith("Windows Server", StringComparison.OrdinalIgnoreCase)) return product;
        if (build >= 22000) return "Windows 11";
        if (build is >= 10240) return "Windows 10";
        if (product.StartsWith("Windows 11", StringComparison.OrdinalIgnoreCase)) return "Windows 11";
        if (product.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase)) return "Windows 10";
        return product.Length == 0 ? "Windows" : product;
    }

    private static string ArchitectureName(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "ARM64",
        Architecture.X86 => "x86",
        Architecture.Arm => "ARM",
        _ => "unknown",
    };

    private static string? MachineName(ushort machine) => machine switch
    {
        ImageFileMachineAmd64 => "x64",
        ImageFileMachineArm64 => "ARM64",
        ImageFileMachineI386 => "x86",
        ImageFileMachineArm => "ARM",
        _ => null,
    };

    private static string? ReadRegistry(string valueName)
    {
        try
        {
            return Registry.GetValue(CurrentVersionKey, valueName, null)?.ToString();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException
                                       or ObjectDisposedException or InvalidCastException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWow64Process2(IntPtr hProcess, out ushort processMachine, out ushort nativeMachine);
}

/// <summary>Text for the error window: its log location in %LOCALAPPDATA% form, without the Windows user name.</summary>
public static class ReportText
{
    public static string ErrorMessage(string logFolder, string? localAppData, string? userProfile) =>
        $"Something went wrong. The app's log is at {DisplayFolder(logFolder, localAppData, userProfile)}.";

    public static string DisplayFolder(string folder, string? localAppData, string? userProfile)
    {
        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full.Length == 0) return folder;
        if (TryUnder(full, localAppData, out var rest)) return "%LOCALAPPDATA%" + rest;
        if (TryUnder(full, userProfile, out var restProfile)) return "%USERPROFILE%" + restProfile;
        return full;
    }

    private static bool TryUnder(string full, string? root, out string rest)
    {
        rest = "";
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return false;
        var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (prefix.Length == 0 || !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        if (full.Length > prefix.Length
            && full[prefix.Length] != Path.DirectorySeparatorChar
            && full[prefix.Length] != Path.AltDirectorySeparatorChar)
        {
            return false;
        }
        rest = full[prefix.Length..];
        return true;
    }
}
