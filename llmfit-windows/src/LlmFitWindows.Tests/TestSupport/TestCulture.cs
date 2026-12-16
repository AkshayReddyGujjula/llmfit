using System.Globalization;
using System.Runtime.CompilerServices;

namespace LlmFitWindows.Tests.TestSupport;

/// <summary>
/// Sets the region settings for one whole test run when <c>LLMFIT_TEST_CULTURE</c> is set (for example
/// <c>tr-TR</c>, <c>ar-SA</c> or <c>de-DE</c>), without changing Windows. Applies to the test threads only.
/// </summary>
internal static class TestCulture
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        var name = Environment.GetEnvironmentVariable("LLMFIT_TEST_CULTURE");
        if (string.IsNullOrWhiteSpace(name)) return;
        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(name.Trim());
        }
        catch (CultureNotFoundException)
        {
            return;
        }
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
