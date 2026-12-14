using System;

namespace AppLauncher
{
    /// <summary>Switches for tools\test-launcher.ps1, read from environment variables. None of them turns a check off.
    /// <code>
    /// APP_LAUNCHER_TEST_LOCALAPPDATA  a folder to use instead of %LOCALAPPDATA% (the app follows it too)
    /// APP_LAUNCHER_TEST_DELAY_MS      wait after each unpacked file, to have time to stop half way
    /// APP_LAUNCHER_TEST_FREE_BYTES    pretend this much disk space is free
    /// APP_LAUNCHER_TEST_THREADS       number of unpacking threads
    /// APP_LAUNCHER_TEST_THEME         light or dark
    /// APP_LAUNCHER_TEST_SHOTS         folder: the live window saves a picture of itself at each stage
    /// APP_LAUNCHER_TEST_SCALE        the screen's scaling in percent, instead of the real one
    /// APP_LAUNCHER_TEST_GALLERY       folder: draw every state in both themes and three sizes there, then exit
    /// APP_LAUNCHER_TEST_HOME          pretend the user's exe is in this folder (for a drive root)
    /// </code></summary>
    internal static class TestHooks
    {
        public const string Prefix = "APP_LAUNCHER_TEST_";

        public static string Get(string name)
        {
            var v = Environment.GetEnvironmentVariable(Prefix + name);
            return string.IsNullOrEmpty(v) ? null : v;
        }

        public static int Number(string name, int fallback) => int.TryParse(Get(name), out var n) ? n : fallback;
    }
}
