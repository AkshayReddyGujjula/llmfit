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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, StringBuilder? name);
}
