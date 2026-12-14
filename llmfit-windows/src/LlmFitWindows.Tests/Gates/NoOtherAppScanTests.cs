using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using LlmFitWindows.Core;
using LlmFitWindows.Tests.TestSupport;
using Xunit.Abstractions;
using static LlmFitWindows.Tests.Gates.NoOtherAppScanner;

namespace LlmFitWindows.Tests.Gates;

/// <summary>Gate 7: the app this one was copied from leaves no trace, and nothing holds personal data. Scans the whole
/// llmfit-windows source tree (without bin, obj, publish, .vs and TestResults) and the published folder and its zip:
/// every file name and every file's bytes (case-insensitive, as UTF-8 and as UTF-16LE, so exe version info, manifests,
/// .pri resources and XAML are covered), text files once string joins and line breaks are removed, and every archive
/// entry, nested archives too. Every file and entry, and every single image inside an .ico file or an exe's icon
/// resources, is compared with the other app's image files and icon images by SHA-256 (a resized or re-encoded copy
/// is not caught).
/// <para>The published checks need tools\publish.ps1 to have run. With LLMFIT_WINDOWS_GATE7=strict (publish.ps1 sets
/// it when it runs this gate) a missing published folder or zip is a failure; without it, it is reported and not
/// checked.</para></summary>
/// <summary>Runs a published-artifact Gate 7 test when the target folder and zip exist or strict mode is on;
/// otherwise marks the test Skipped with a clear reason instead of reporting green without checking.</summary>
public sealed class PublishedAppFactAttribute : FactAttribute
{
    public PublishedAppFactAttribute()
    {
        if (NoOtherAppScanTests.IsStrict()) return;
        var (folder, zip) = NoOtherAppScanTests.ResolvePublishedTarget();
        var hasFolder = Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
        var hasZip = File.Exists(zip);
        if (!hasFolder || !hasZip)
            Skip = $"Not checked: {(hasFolder ? "" : $"no published folder at {folder}. ")}{(hasZip ? "" : $"no zip at {zip}. ")}Run tools\\publish.ps1 first.";
    }
}

public sealed class NoOtherAppScanTests(ITestOutputHelper output)
{
    internal const string StrictVariable = "LLMFIT_WINDOWS_GATE7";
    internal const string TargetDirVariable = "LLMFIT_WINDOWS_GATE7_DIR";
    internal const string TargetZipVariable = "LLMFIT_WINDOWS_GATE7_ZIP";

    internal static bool IsStrict() =>
        string.Equals(Environment.GetEnvironmentVariable(StrictVariable), "strict", StringComparison.OrdinalIgnoreCase);

    private static bool Strict => IsStrict();

    internal static (string Folder, string Zip) ResolvePublishedTarget()
    {
        var dir = Environment.GetEnvironmentVariable(TargetDirVariable);
        var zip = Environment.GetEnvironmentVariable(TargetZipVariable);
        var defaultFolder = Path.Combine(ProjectRoot(), "publish", ProductInfo.ProductName);
        var folder = string.IsNullOrWhiteSpace(dir) ? defaultFolder : dir.Trim();
        var zipPath = string.IsNullOrWhiteSpace(zip) ? folder + ".zip" : zip.Trim();
        return (folder, zipPath);
    }

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", "publish", ".vs", "TestResults" };

    [Fact]
    public void Source_tree_has_no_trace_of_the_other_app()
    {
        var root = ProjectRoot();
        var files = SourceFiles(root).ToList();
        Assert.True(files.Count > 20, $"Only {files.Count} files found under {root}; the scan is looking in the wrong place.");
        var hits = new List<string>();
        foreach (var f in files)
        {
            var rel = Path.GetRelativePath(root, f);
            Visit(new ScanItem(rel, rel, File.ReadAllBytes(f)), item => hits.AddRange(OtherAppHits(item)), hits.Add);
        }
        Assert.True(hits.Count == 0, $"{hits.Count} hit(s) in the source tree:\n" + string.Join("\n", hits.Take(50)));
    }

    [PublishedAppFact]
    public void Published_folder_and_zip_have_no_trace_of_the_other_app()
    {
        var (folder, zip) = PublishedApp();
        var hits = new List<string>();
        var seen = 0;
        foreach (var item in PublishedItems(folder, zip))
            Visit(item, i => { seen++; hits.AddRange(OtherAppHits(i)); }, hits.Add);
        if (folder is not null) Assert.True(seen > 50, $"Only {seen} published files and entries were scanned.");
        Assert.True(hits.Count == 0, $"{hits.Count} hit(s) in the published app:\n" + string.Join("\n", hits.Take(50)));
    }

    [PublishedAppFact]
    public void Published_zip_matches_the_published_folder()
    {
        var (folder, zip) = PublishedApp();
        if (folder is null || zip is null) return;
        var isStagingCheck = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TargetDirVariable));
        var inFolder = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => (Rel: Path.GetRelativePath(folder, f).Replace('\\', '/'), Full: f))
            .Where(x => isStagingCheck || (!string.Equals(x.Rel, "settings.json", StringComparison.OrdinalIgnoreCase)
                && !x.Rel.StartsWith("logs/", StringComparison.OrdinalIgnoreCase)))
            .ToDictionary(x => x.Rel, x => Hash(File.ReadAllBytes(x.Full)), StringComparer.OrdinalIgnoreCase);
        var inZip = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var prefix = ProductInfo.ProductName + "/";
        using (var archive = ZipFile.OpenRead(zip))
            foreach (var e in archive.Entries.Where(e => !e.FullName.EndsWith('/')))
            {
                Assert.True(e.FullName.StartsWith(prefix, StringComparison.Ordinal), $"zip entry {e.FullName} is not inside {prefix}");
                var rel = e.FullName[prefix.Length..];
                Assert.False(string.Equals(rel, "settings.json", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("logs/", StringComparison.OrdinalIgnoreCase),
                    $"zip must not contain portable user data: {e.FullName}");
                using var ms = new MemoryStream();
                using (var s = e.Open()) s.CopyTo(ms);
                inZip[rel] = Hash(ms.ToArray());
            }
        var problems = inFolder.Keys.Except(inZip.Keys, StringComparer.OrdinalIgnoreCase).Select(k => $"only in the folder: {k}")
            .Concat(inZip.Keys.Except(inFolder.Keys, StringComparer.OrdinalIgnoreCase).Select(k => $"only in the zip: {k}"))
            .Concat(inFolder.Where(kv => inZip.TryGetValue(kv.Key, out var h) && h != kv.Value).Select(kv => $"different: {kv.Key}"))
            .ToList();
        Assert.True(problems.Count == 0,
            $"The zip is stale ({problems.Count} difference(s)). Run tools\\publish.ps1 again.\n" + string.Join("\n", problems.Take(30)));
    }

    [Fact]
    public void Committed_sources_and_fixtures_hold_no_personal_data()
    {
        var root = ProjectRoot();
        // The login, machine and domain as whole words (a longer word that starts with the same letters, such as a
        // model author, is not a hit), anyone's home folder path, and the resolved builder profile and checkout paths.
        var words = ThisUserAndMachine();
        var explicitPaths = BuilderAndCheckoutPaths(Directory.GetParent(root)?.FullName);
        var hits = new List<string>();
        foreach (var f in SourceFiles(root).Where(IsCommitted(root)))
        {
            var rel = Path.GetRelativePath(root, f);
            Visit(new ScanItem(rel, rel, File.ReadAllBytes(f)), item => hits.AddRange(PersonalHits(item, words, words, explicitPaths: explicitPaths)), hits.Add);
        }
        Assert.True(hits.Count == 0, $"{hits.Count} hit(s) of personal data:\n" + string.Join("\n", hits.Take(50)));
    }

    /// <summary>The published folder and zip, the engine exe included, hold no build path (see
    /// <see cref="HomePathRule.BuildPaths"/>), no home path with the login in it, no resolved builder profile or
    /// checkout path, and no machine or domain name; no published file name holds the login.</summary>
    [PublishedAppFact]
    public void Published_app_holds_no_personal_data()
    {
        var (folder, zip) = PublishedApp();
        var inBytes = ThisUserAndMachine(includeUser: false);
        var inNames = ThisUserAndMachine();
        string[] login = [Environment.UserName.ToLowerInvariant()];
        var explicitPaths = BuilderAndCheckoutPaths(Directory.GetParent(ProjectRoot())?.FullName);
        var hits = new List<string>();
        foreach (var item in PublishedItems(folder, zip))
            Visit(item, i => hits.AddRange(PersonalHits(i, inBytes, inNames, IsEngine(i) ? HomePathRule.EngineData : HomePathRule.BuildPaths, login, explicitPaths)), hits.Add);
        Assert.True(hits.Count == 0, $"{hits.Count} published file(s) hold personal data:\n" + string.Join("\n", hits.Take(50)));
    }

    /// <summary>The same checks on the engine folder the app ships from (llmfit.exe, the runtime dll, engine.json and
    /// LICENSE), without waiting for a published app.</summary>
    [LiveEngineFact]
    public void Engine_folder_holds_no_personal_data_and_no_trace_of_the_other_app()
    {
        LiveEngines.Require();
        var folder = Path.Combine(ProjectRoot(), "engine");
        string[] shipped = ["llmfit.exe", "vcruntime140.dll", "engine.json", "LICENSE"];
        var explicitPaths = BuilderAndCheckoutPaths(Directory.GetParent(ProjectRoot())?.FullName);
        var hits = new List<string>();
        foreach (var name in shipped)
            Visit(new ScanItem("engine/" + name, "engine/" + name, File.ReadAllBytes(Path.Combine(folder, name))), i =>
            {
                hits.AddRange(OtherAppHits(i));
                hits.AddRange(PersonalHits(i, ThisUserAndMachine(includeUser: false), ThisUserAndMachine(),
                    IsEngine(i) ? HomePathRule.EngineData : HomePathRule.BuildPaths, [Environment.UserName.ToLowerInvariant()], explicitPaths));
            }, hits.Add);
        Assert.True(hits.Count == 0, $"{hits.Count} hit(s) in engine\\:\n" + string.Join("\n", hits.Take(30)));
    }

    // ---- The checks find what they should ----

    [Fact]
    public void The_scanner_finds_planted_needles()
    {
        foreach (var needle in Needles)
        {
            var mixed = string.Concat(needle.Select((c, i) => i % 2 == 0 ? char.ToUpperInvariant(c) : c));
            Assert.NotEmpty(Hits(new ScanItem("utf8", "a.bin", Encoding.UTF8.GetBytes("x " + mixed + " y"))));
            Assert.NotEmpty(Hits(new ScanItem("utf16-odd", "a.bin", [0x4D, .. Encoding.Unicode.GetBytes("a" + mixed + "b")])));
            Assert.NotEmpty(Hits(new ScanItem("utf16", "a.bin", Encoding.Unicode.GetBytes(mixed))));
            Assert.NotEmpty(Hits(new ScanItem("name", "folder/" + mixed + ".png", [1, 2, 3])));

            // Split across a string join or a line break in a text file.
            var a = mixed[..3];
            var b = mixed[3..];
            Assert.NotEmpty(Hits(Text("Split.cs", $"var s = \"{a}\" + \"{b}\";")));
            Assert.NotEmpty(Hits(Text("Split.cs", $"var s = \"{a}\" +\r\n        $\"{b}\";")));
            Assert.NotEmpty(Hits(Text("Split.ps1", $"$s = '{a}' + '{b}'")));
            Assert.NotEmpty(Hits(Text("Split.xaml", $"<TextBlock Text=\"{a}\n            {b}\" />")));
            Assert.NotEmpty(Hits(new ScanItem("utf16-text", "Split.json", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes($"\"{a}\n{b}\"")])));

            // Inside an archive inside an archive, by entry name and by entry bytes.
            var inner = Zip(("notes.txt", Encoding.UTF8.GetBytes("about " + mixed)), (mixed + ".dat", [9]));
            var outer = Zip(("readme.txt", "clean"u8.ToArray()), ("licenses/inner.nupkg", inner));
            var nested = Hits(new ScanItem("outer.bin", "outer.bin", outer));
            Assert.Contains(nested, h => h.StartsWith("outer.bin!licenses/inner.nupkg!notes.txt:", StringComparison.Ordinal));
            Assert.Contains(nested, h => h.Contains("the name holds a needle", StringComparison.Ordinal) && h.Contains('!'));
        }
        Assert.Empty(Hits(Text("Clean.cs", "var s = \"llmfit\" + \" fits models to this PC\";")));

        // An image hash inside a nested archive is found (with a stand-in hash, since the real images are not here).
        var picture = new byte[] { 1, 2, 3, 4, 5 };
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Hash(picture) };
        var deep = Zip(("x.zip", Zip(("logo.png", picture))));
        var found = new List<string>();
        Visit(new ScanItem("deep.zip", "deep.zip", deep), i => found.AddRange(OtherAppHits(i, hashes)), found.Add);
        Assert.Contains(found, h => h.StartsWith("deep.zip!x.zip!logo.png:", StringComparison.Ordinal) && h.Contains("icon or logo", StringComparison.Ordinal));

        // A file that looks like an archive but does not open is reported.
        var broken = new List<string>();
        Visit(new ScanItem("bad.zip", "bad.zip", [0x50, 0x4B, 0x03, 0x04, 0, 0, 0]), _ => { }, broken.Add);
        Assert.Single(broken);
    }

    [Fact]
    public void The_personal_data_check_finds_planted_paths_and_names()
    {
        string[] words = ["zedname", "zedmachine"];
        // Planted paths are built at run time (see Fill), so this file holds no home path itself.
        string[] bad = Fill(
        [
            @"model at C:\U\otheruser\models\a.gguf",
            @"{""path"": ""C:\\U\\someone-else\\.cache""}",
            "c:/u/Other.User/AppData",
            "cache in /H/otheruser/.cache/llmfit",
            "git bash: /c/U/otheruser/src",
            "mac: /U/otheruser/Library",
            @"relative \U\otheruser\x",
            "built on zedmachine today",
        ]);
        foreach (var text in bad)
        {
            Assert.True(PersonalHits(Text("a.txt", text), words, words).Any(), $"not found as UTF-8: {text}");
            Assert.True(PersonalHits(new ScanItem("b", "b.bin", [0x41, .. Encoding.Unicode.GetBytes(text)]), words, words).Any(), $"not found as UTF-16LE: {text}");
        }
        string[] clean =
        [
            @"Copy it to C:\Users\<you>\Desktop or %USERPROFILE%\Desktop",
            @"C:\Users\Public\Documents and C:\Users\Default",
            "$env:USERPROFILE and {user} and C:\\Users\\%USERNAME%\\x",
            "https://huggingface.co/api/users/someone-model and github.com/users/x",
            "the model zednamex/Llama-3 by an author",
            "/home/user/.ollama is llmfit's example path",
            @"C:\Users\...\llmfit",
        ];
        foreach (var text in clean)
        {
            var hits = PersonalHits(Text("c.txt", text), words, []).ToList();
            Assert.True(hits.Count == 0, $"false hit on: {text}\n{string.Join("\n", hits)}");
        }
        // The login in a file name, and a home path in a file name.
        Assert.NotEmpty(PersonalHits(new ScanItem("n", "notes/zedname-notes.txt", []), [], words));
        Assert.NotEmpty(PersonalHits(new ScanItem("n", Fill(["C:/U/otheruser/x.txt"])[0], []), [], []));
        // Inside a zip.
        var found = new List<string>();
        Visit(new ScanItem("p.zip", "p.zip", Zip(("cfg.json", Encoding.UTF8.GetBytes(Fill([@"C:\\U\\otheruser\\x"])[0])))),
            i => found.AddRange(PersonalHits(i, [], [])), found.Add);
        Assert.Contains(found, h => h.StartsWith("p.zip!cfg.json:", StringComparison.Ordinal));

        // The published rule: build paths and the login count, other people's Unix paths in llmfit's data do not.
        string[] login = ["zedname"];
        bool Build(string text) => PersonalHits(Text("e.bin", Fill([text])[0]), [], [], HomePathRule.BuildPaths, login).Any();
        Assert.True(Build(@"C:\U\otheruser\.cargo\registry\src\x.rs"), "a Windows build path");
        Assert.True(Build(@"D:\U\otheruser\src\app"), "any Windows drive path into a person's folder");
        Assert.True(Build("/U/otheruser/.cargo/registry/src/x.rs"), "a mac build path into .cargo");
        Assert.True(Build("/H/otheruser/.rustup/toolchains/x"), "a Linux build path into .rustup");
        Assert.True(Build("/H/zedname/.cache/llmfit"), "a home path with the login");
        Assert.False(Build(@"""model"":""/H/otheruser/.cache/llmfit/models/a.gguf"""), "llmfit's community benchmark row");
        Assert.False(Build("mlx_lm.benchmark --model /U/c/.lmstudio/models/x"), "llmfit's community benchmark row");
        Assert.False(Build(@"C:\U\ContainerAdministrator\.nuget\packages\x"), "Microsoft's container build account");
        Assert.False(Build("PATH=.local/bin:/H/otheruser/.local/opt/rocm/bin"), "a Unix PATH list: 'bin:' is not a drive letter");
        Assert.False(Build("StandardOutput=append:/H/otheruser/llama-server.log"), "'append:' is not a drive letter");

        // In llmfit.exe a submitter's Windows path inside a known community benchmark commandSnippet is upstream data;
        // a different build account's Windows source path, a .cargo/.rustup/.nuget build path, and the login all count.
        bool Engine(string text) => PersonalHits(Text("engine/llmfit.exe", Fill([text])[0]), [], [], HomePathRule.EngineData, login).Any();
        Assert.False(Engine(@"""commandSnippet"": ""& 'C:\\U\\otheruser\\Documents\\run.ps1'"""), "a benchmark row's Windows path");
        Assert.True(Engine(@"C:\U\otheruser\.cargo\registry\src\x.rs"), "a Windows build path in the engine");
        Assert.True(Engine(@"C:\U\otherbuilder\src\llmfit\src\main.rs"), "another build account's Windows source path in the engine");
        Assert.True(Engine(@"C:\U\zedname\Documents\x"), "the login in the engine");
        Assert.False(Engine(@"C:\U\runneradmin\.cargo\registry\src\x.rs"), "GitHub's build account");
        Assert.True(Engine(@"C:\U\runneradmin2\.cargo\registry\src\x.rs"), "a person whose name starts like GitHub's build account");

        // Explicit resolved builder profile and checkout paths outside the default profile root are caught in all slash spellings.
        string[] explicitPaths = [@"D:\Profiles\demo-owner", @"E:\work\llmfit-upstream"];
        foreach (var leaked in new[]
        {
            @"D:\Profiles\demo-owner\Desktop\model.gguf",
            @"{""p"": ""D:\\Profiles\\demo-owner\\x""}",
            "d:/profiles/demo-owner/settings.json",
            "/d/profiles/demo-owner/src",
            @"E:\work\llmfit-upstream\llmfit-tui\src\main.rs",
            "e:/work/llmfit-upstream/Cargo.toml",
        })
        {
            Assert.NotEmpty(PersonalHits(Text("a.bin", leaked), [], [], HomePathRule.BuildPaths, login, explicitPaths));
            Assert.NotEmpty(PersonalHits(new ScanItem("b", "b.bin", [0x41, .. Encoding.Unicode.GetBytes(leaked)]), [], [], HomePathRule.BuildPaths, login, explicitPaths));
        }
        Assert.Empty(PersonalHits(Text("clean.bin", @"D:\Profiles\demo-owner2\x"), [], [], HomePathRule.BuildPaths, login, explicitPaths));
    }

    [Fact]
    public void Strict_mode_fails_when_nothing_is_published()
    {
        var missing = Path.Combine(Path.GetTempPath(), "llmfit-windows-gate7-missing-" + Guid.NewGuid().ToString("N"));
        var ex = Record.Exception(() => CheckPublished(missing, missing + ".zip", strict: true));
        Assert.NotNull(ex);
        Assert.Contains("publish.ps1", ex!.Message, StringComparison.Ordinal);
        Assert.Equal((null, null), CheckPublished(missing, missing + ".zip", strict: false));
    }

    [Fact]
    public void The_icon_check_reads_the_images_inside_an_exe_and_an_ico()
    {
        var root = ProjectRoot();
        var ico = File.ReadAllBytes(Path.Combine(root, "assets", "icon", "AppIcon.ico"));
        var icoImages = IconImages(ico).Select(i => Hash(i.Image)).ToList();
        Assert.NotEmpty(icoImages);

        // A re-packed .ico holding one planted image is found by that image's hash.
        var planted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { icoImages[0] };
        Assert.Contains(OtherAppHits(new ScanItem("x.ico", "x.ico", ico), planted), h => h.Contains("icon image", StringComparison.Ordinal));
        Assert.Empty(IconImages(Encoding.UTF8.GetBytes("MZ not really a program, padded to the size of a DOS header....")));

        // The app exe (the staged or published one, else a build) carries the same images as RT_ICON resources.
        var (targetFolder, _) = ResolvePublishedTarget();
        var exe = new[]
            {
                Path.Combine(targetFolder, "LlmFitWindows.exe"),
                Path.Combine(root, "publish", ProductInfo.ProductName, "LlmFitWindows.exe"),
            }
            .Concat(Directory.Exists(Path.Combine(root, "src", "LlmFitWindows.App", "bin"))
                ? Directory.EnumerateFiles(Path.Combine(root, "src", "LlmFitWindows.App", "bin"), "LlmFitWindows.exe", SearchOption.AllDirectories)
                : [])
            .FirstOrDefault(File.Exists);
        if (exe is null)
        {
            Assert.False(Strict, "Gate 7 (strict): no LlmFitWindows.exe to read the icon from. Build or publish the app first.");
            output.WriteLine("Not checked: no LlmFitWindows.exe yet, so the exe half of the icon check did not run.");
            return;
        }
        var exeBytes = File.ReadAllBytes(exe);
        var exeImages = IconImages(exeBytes).Select(i => Hash(i.Image)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        output.WriteLine($"{exe}: {exeImages.Count} icon images, the .ico has {icoImages.Count}");
        Assert.All(icoImages, h => Assert.Contains(h, exeImages));
        Assert.Contains(OtherAppHits(new ScanItem("x.exe", "x.exe", exeBytes), planted), h => h.Contains("icon resource", StringComparison.Ordinal));
        Assert.DoesNotContain(OtherAppHits(new ScanItem("x.exe", "x.exe", exeBytes)), h => h.Contains("icon", StringComparison.Ordinal));
    }

    // ---- Helpers ----

    private static List<string> Hits(ScanItem item)
    {
        var hits = new List<string>();
        Visit(item, i => hits.AddRange(OtherAppHits(i)), hits.Add);
        return hits;
    }

    /// <summary>Puts the home folder names into planted paths: a "U" segment becomes Users, "u" users and "H" home.</summary>
    private static string[] Fill(string[] texts)
    {
        var users = "Us" + "ers";
        var home = "ho" + "me";
        return [.. texts.Select(t => t
            .Replace(@"\U\", @"\" + users + @"\").Replace("/U/", "/" + users + "/")
            .Replace("/u/", "/" + users.ToLowerInvariant() + "/").Replace("/H/", "/" + home + "/"))];
    }

    /// <summary>The engine (llmfit.exe in the folder or in the zip).</summary>
    private static bool IsEngine(ScanItem item) =>
        item.Name.Replace('\\', '/').EndsWith("engine/llmfit.exe", StringComparison.OrdinalIgnoreCase);

    private static ScanItem Text(string name, string text) => new(name, name, Encoding.UTF8.GetBytes(text));

    private static byte[] Zip(params (string Name, byte[] Bytes)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in entries)
            {
                using var s = archive.CreateEntry(name).Open();
                s.Write(bytes);
            }
        return ms.ToArray();
    }

    private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    /// <summary>The published folder and zip, or nulls when they are missing and the run is not strict.</summary>
    private (string? Folder, string? Zip) PublishedApp()
    {
        var (targetFolder, targetZip) = ResolvePublishedTarget();
        var result = CheckPublished(targetFolder, targetZip, Strict);
        if (result.Folder is null || result.Zip is null)
            output.WriteLine($"Not checked: the published folder or zip is missing. Run tools\\publish.ps1, which runs this gate with {StrictVariable}=strict.");
        return result;
    }

    private static (string? Folder, string? Zip) CheckPublished(string folder, string zip, bool strict)
    {
        var hasFolder = Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
        var hasZip = File.Exists(zip);
        if (strict && (!hasFolder || !hasZip))
            throw new Xunit.Sdk.XunitException(
                $"Gate 7 ({StrictVariable}=strict): {(hasFolder ? "" : $"no published folder at {folder}. ")}{(hasZip ? "" : $"no zip at {zip}. ")}Run tools\\publish.ps1 first.");
        return (hasFolder ? folder : null, hasZip ? zip : null);
    }

    /// <summary>Every published file (named by its path in the folder) and the zip itself (opened by <see cref="Visit"/>).</summary>
    private static IEnumerable<ScanItem> PublishedItems(string? folder, string? zip)
    {
        if (folder is not null)
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(folder, f);
                yield return new ScanItem(rel, rel, File.ReadAllBytes(f));
            }
        if (zip is not null) yield return new ScanItem("zip", Path.GetFileName(zip), File.ReadAllBytes(zip));
    }

    /// <summary>The llmfit-windows folder: the one holding LlmFitWindows.slnx, found from the test's own folder.</summary>
    internal static string ProjectRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "LlmFitWindows.slnx"))) return d.FullName;
        throw new InvalidOperationException("LlmFitWindows.slnx not found above " + AppContext.BaseDirectory);
    }

    private static IEnumerable<string> SourceFiles(string root)
    {
        var stack = new Stack<string>([root]);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var f in Directory.EnumerateFiles(dir)) yield return f;
            foreach (var d in Directory.EnumerateDirectories(dir))
                if (!SkippedFolders.Contains(Path.GetFileName(d))) stack.Push(d);
        }
    }

    /// <summary>The files git keeps: everything but the engine\ folder's built files (only engine.json is committed;
    /// the engine exe is built or fetched on each machine).</summary>
    private static Func<string, bool> IsCommitted(string root) => f =>
    {
        var rel = Path.GetRelativePath(root, f);
        return !rel.StartsWith("engine" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
               || string.Equals(rel, Path.Combine("engine", "engine.json"), StringComparison.OrdinalIgnoreCase);
    };
}
