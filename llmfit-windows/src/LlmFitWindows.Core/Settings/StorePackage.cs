using System.Runtime.InteropServices;
using System.Text;

namespace LlmFitWindows.Core.Settings;

/// <summary>The Microsoft Store package. Windows keeps a new AppData folder of a packaged app private to it and deletes it
/// with the app, so llama.cpp could not open a model that llmfit downloaded to its default folder.</summary>
public static class StorePackage
{
    public const string ModelsDirVariable = "LLMFIT_MODELS_DIR";

    /// <summary>True when Windows started the app from its package.</summary>
    public static bool IsPackaged { get; } = Packaged();

    /// <summary>The package family name when Windows started the app from its package, else null. The folder of a
    /// packaged app is under Packages\&lt;this name&gt;\LocalState.</summary>
    public static string? PackageFamilyName { get; } = CurrentPackageFamilyName();

    /// <summary>The models folder to give llmfit, or null to leave its default. A folder the user chose wins. Then the
    /// package's own folder when it is there, so that a later normal install does not hide its models. Then llmfit's
    /// default folder when that is there already (Windows uses the real one then). Else a new folder outside AppData.</summary>
    public static string? ModelsFolder(bool packaged, string? chosen, string localAppData, string userProfile)
    {
        if (!packaged || !string.IsNullOrWhiteSpace(chosen)) return null;
        var own = Path.Combine(userProfile, "llmfit", "models");
        return !Directory.Exists(own) && Directory.Exists(Path.Combine(localAppData, "llmfit", "models")) ? null : own;
    }

    private static bool Packaged()
    {
        var length = 0;
        return GetCurrentPackageFullName(ref length, null) == 122; // ERROR_INSUFFICIENT_BUFFER: there is a name
    }

    /// <summary>Asks Windows for the current package family name (never the versioned full name). Null when the app
    /// is not started from a package.</summary>
    private static string? CurrentPackageFamilyName()
    {
        var length = 0;
        if (GetCurrentPackageFamilyName(ref length, null) != 122 || length <= 0) return null; // ERROR_INSUFFICIENT_BUFFER
        var name = new StringBuilder(length);
        return GetCurrentPackageFamilyName(ref length, name) == 0 ? name.ToString() : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, StringBuilder? name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref int packageFamilyNameLength, StringBuilder? packageFamilyName);
}
