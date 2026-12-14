using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace AppLauncher
{
    /// <summary>The product's names, texts and colours, from launcher.ini inside the exe.</summary>
    internal static class Config
    {
        private static readonly Dictionary<string, string> Values = Load();

        private static Dictionary<string, string> Load()
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var s = Resource("launcher.ini"))
            using (var r = new StreamReader(s))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    line = line.Trim();
                    var eq = line.IndexOf('=');
                    if (line.Length == 0 || line[0] == '#' || eq < 1) continue;
                    values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            return values;
        }

        public static Stream Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        public static string Get(string key) =>
            Values.TryGetValue(key, out var v) ? v : throw new InvalidOperationException("launcher.ini has no " + key);

        public static string Get(string key, string fallback) => Values.TryGetValue(key, out var v) ? v : fallback;

        public static int Number(string key, int fallback) =>
            int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

        public static string Key => Get("key");
        public static string Name => Get("name");
        public static string Version => Get("version");
        public static string AppExe => Get("app.exe");
        public static string LocalFolder => Get("local.folder");

        /// <summary>A text with its {places} filled in. Pairs: "free", "12 MB", ...</summary>
        public static string Text(string key, params string[] pairs)
        {
            var t = Get(key).Replace("{name}", Name);
            for (var i = 0; i + 1 < pairs.Length; i += 2) t = t.Replace("{" + pairs[i] + "}", pairs[i + 1]);
            return t;
        }

        /// <summary>True when one of the arguments is in the list under <paramref name="key"/> (separated by spaces).</summary>
        public static bool HasArg(string[] args, string key)
        {
            foreach (var want in Get(key, "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                foreach (var a in args)
                    if (string.Equals(a, want, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Bytes as people read them: "263 MB", "1.4 GB" (1 MB = 1024 x 1024 bytes, as Windows shows it).</summary>
        public static string Size(long bytes)
        {
            var mb = bytes / 1048576.0;
            return mb >= 1000
                ? (mb / 1024).ToString("0.0", CultureInfo.CurrentCulture) + " GB"
                : Math.Max(bytes > 0 ? 1 : 0, Math.Round(mb)).ToString("0", CultureInfo.CurrentCulture) + " MB";
        }
    }
}
