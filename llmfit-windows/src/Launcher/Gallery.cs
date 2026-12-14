using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AppLauncher
{
    /// <summary>Test pictures of every state, in both themes at 100, 150 and 200%, drawn by the same code as the real
    /// window. Started with APP_LAUNCHER_TEST_GALLERY; tools\test-launcher.ps1 runs it on a desktop of its own, so
    /// nothing shows on the user's screen.</summary>
    internal static class Gallery
    {
        public static void Draw(string folder)
        {
            Application.SetCompatibleTextRenderingDefault(false);
            const long total = 263L * 1048576;
            var views = new List<KeyValuePair<string, View>>();
            void Add(string name, View v) => views.Add(new KeyValuePair<string, View>(name, v));
            Add("1-start", new View { Step = Step.Checking, Bar = 0.02, Turn = 0.1 });
            Add("2-middle", new View { Step = Step.Unpacking, Done = total * 56 / 100, Total = total, Bar = 0.54, Turn = 0.35 });
            Add("3-check", new View { Step = Step.Testing, Bar = 0.97, Turn = 0.7 });
            Add("4-ready", new View { Step = Step.Ready, Bar = 1 });
            Add("5-repair", new View { FirstTime = false, Step = Step.Checking, Done = total / 2, Total = total, Bar = 0.25, Turn = 0.5 });
            Add("6-small", new View { Full = false, Step = Step.Ready, Turn = 0.55 });
            var product = @"C:\Long folder name\AppData\Local\" + Config.LocalFolder;
            var i = 7;
            foreach (var kind in new[] { "space", "damaged", "folder", "inuse", "older", "check", "start", "slow", "other" })
            {
                var pairs = new[]
                {
                    "needed", Config.Size(total + 50 * 1048576L), "free", Config.Size(120 * 1048576L), "drive", "C:",
                    "exe", Config.Get("exe"), "folder", product,
                };
                Add(i++ + "-error-" + kind, new View
                {
                    Problem = new Problem
                    {
                        Kind = kind, StillStarting = kind == "slow", Title = Config.Text("error." + kind + ".title", pairs),
                        Text = Config.Text("error." + kind + ".text", pairs), Details = "Access to the path '" + product + @"\app' is denied.",
                    },
                });
            }
            foreach (var dark in new[] { false, true })
                foreach (var scale in new[] { 1.0, 1.5, 2.0 })
                    foreach (var pair in views)
                        using (var host = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, AutoScaleMode = AutoScaleMode.None, ShowInTaskbar = false })
                        {
                            var s = new Surface(Theme.Make(dark), scale) { View = pair.Value };
                            var size = s.LogicalSize;
                            host.Controls.Add(s);
                            host.Show();
                            host.Size = s.Size = new Size((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale));
                            s.Arrange();
                            s.SavePicture(Path.Combine(folder, (dark ? "dark" : "light") + "-" + (int)(scale * 100) + "-" + pair.Key + ".png"));
                        }
        }
    }
}
