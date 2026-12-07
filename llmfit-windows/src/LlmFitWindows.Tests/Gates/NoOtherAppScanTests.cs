using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using LlmFitWindows.Core;

namespace LlmFitWindows.Tests.Gates;

/// <summary>Gate 7: the app this one was copied from leaves no trace. Scans the whole llmfit-windows source tree
/// (without bin, obj, publish, .vs and TestResults) and, when it exists, the whole published folder and its zip:
/// every file's bytes (case-insensitive, as UTF-8 and as UTF-16LE, so exe version info, manifests, .pri resources and
/// XAML are covered) and every file name. Expects zero hits. Also checks every file against the other app's icon and
/// logo files by SHA-256, and committed sources and fixtures for the current user name and machine name.
/// <para>The needles are built at run time from reversed text, so this file never matches itself.</para></summary>
public sealed class NoOtherAppScanTests
{
    private static string Rev(string s) => new([.. s.Reverse()]);

    /// <summary>The three names of spec section 6 item 7, lower case.</summary>
    internal static readonly string[] Needles = [Rev("rnoocar"), Rev("nooccar"), Rev("moc.rnoocar")];

    /// <summary>SHA-256 of the other app's icon and logo files (its app icon, its light and dark logos and its logo
    /// source picture), taken once from that repository on 7 Dec 2026.</summary>
    internal static readonly HashSet<string> OtherAppImageHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        "3e83156e918e9044fc495dd1a5e18b4fb95e3c3a527f84f324cb0c8484f5b951",
        "8554b8ac3a7877503a8c2f867a1476fad5be31ec3baf2248a9907cf017e5c22d",
        "e4f75081c6cb6786165c82b0c305e27e1b65c82b7c909f225cce1fa413ee9fd9",
        "0d5d46956671dee8858434da00538312d1666945f8a9653dfbbcd3d6540fcf8c",
    };

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", "publish", ".vs", "TestResults" };

    [Fact]
    public void Source_tree_has_no_trace_of_the_other_app()
    {
        var root = ProjectRoot();
        var hits = new List<string>();
        var files = SourceFiles(root).ToList();
        Assert.True(files.Count > 20, $"Only {files.Count} files found under {root}; the scan is looking in the wrong place.");
        foreach (var f in files) ScanFile(f, root, hits);
        Assert.True(hits.Count == 0, $"{hits.Count} hit(s) in the source tree:\n" + string.Join("\n", hits.Take(50)));
    }

    [Fact]
    public void Published_folder_and_zip_have_no_trace_of_the_other_app()
    {
        var root = ProjectRoot();
        var folder = Path.Combine(root, "publish", ProductInfo.ProductName);
        var zip = folder + ".zip";
        var hits = new List<string>();
        if (Directory.Exists(folder))
        {
            var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList();
            Assert.NotEmpty(files);
            foreach (var f in files) ScanFile(f, folder, hits);
        }
        if (File.Exists(zip))
        {
            using var archive = ZipFile.OpenRead(zip);
            foreach (var entry in archive.Entries)
            {
                ScanName(entry.FullName, "zip:" + entry.FullName, hits);
                if (entry.Length == 0) continue;
                using var ms = new MemoryStream();
                using (var s = entry.Open()) s.CopyTo(ms);
                ScanBytes(ms.ToArray(), "zip:" + entry.FullName, hits);
            }
        }
        // Nothing published yet is not a failure: the source tree test still runs. tools\publish.ps1 runs this test
        // after it publishes.
        Assert.True(hits.Count == 0, $"{hits.Count} hit(s) in the published app:\n" + string.Join("\n", hits.Take(50)));
    }

    [Fact]
    public void Committed_sources_and_fixtures_hold_no_user_or_machine_name()
    {
        var root = ProjectRoot();
        // Matched as a whole word (not inside a longer word), so a model author whose name starts with the same letters
        // is not a hit; a path such as C:\Users\<name>\ is.
        var names = new[] { Environment.UserName, Environment.MachineName }
            .Where(n => !string.IsNullOrWhiteSpace(n) && n.Length >= 3).Select(n => n.ToLowerInvariant()).Distinct().ToList();
        var hits = new List<string>();
        foreach (var f in SourceFiles(root).Where(IsCommitted(root)))
        {
            var rel = Path.GetRelativePath(root, f);
            var bytes = File.ReadAllBytes(f);
            foreach (var n in names)
            {
                if (IndexOfWord(Encoding.UTF8.GetBytes(rel.ToLowerInvariant()), n, 1) >= 0) hits.Add($"{rel}: the name is in the file name");
                if (IndexOfWord(bytes, n, 1) >= 0) hits.Add($"{rel}: a user or machine name (UTF-8)");
                if (IndexOfWord(bytes, n, 2) >= 0) hits.Add($"{rel}: a user or machine name (UTF-16LE)");
            }
        }
        Assert.True(hits.Count == 0, $"{hits.Count} file(s) hold personal data:\n" + string.Join("\n", hits.Take(50)));
    }

    /// <summary>The published app holds no user or machine name (a pdb or a dll's debug entry would carry the build
    /// path). engine\llmfit.exe is left out here, by name: a Rust build embeds its cargo registry paths, which hold the
    /// builder's user name, and only the engine build can remove them (a path remap). Remove this exception once the
    /// engine is built that way.</summary>
    [Fact]
    public void Published_app_holds_no_user_or_machine_name()
    {
        var folder = Path.Combine(ProjectRoot(), "publish", ProductInfo.ProductName);
        if (!Directory.Exists(folder)) return;
        var names = new[] { Environment.UserName, Environment.MachineName }
            .Where(n => !string.IsNullOrWhiteSpace(n) && n.Length >= 3).Select(n => n.ToLowerInvariant()).Distinct().ToList();
        var engineExe = Path.Combine("engine", "llmfit.exe");
        var hits = new List<string>();
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(folder, f);
            if (string.Equals(rel, engineExe, StringComparison.OrdinalIgnoreCase)) continue;
            var bytes = File.ReadAllBytes(f);
            foreach (var n in names)
            {
                if (IndexOfWord(bytes, n, 1) >= 0) hits.Add($"{rel}: a user or machine name (UTF-8)");
                if (IndexOfWord(bytes, n, 2) >= 0) hits.Add($"{rel}: a user or machine name (UTF-16LE)");
            }
        }
        Assert.True(hits.Count == 0, $"{hits.Count} published file(s) hold personal data:\n" + string.Join("\n", hits.Take(50)));
    }

    [Fact]
    public void The_scanner_finds_planted_needles()
    {
        foreach (var needle in Needles)
        {
            var mixed = string.Concat(needle.Select((c, i) => i % 2 == 0 ? char.ToUpperInvariant(c) : c));
            var hits = new List<string>();
            ScanBytes(Encoding.UTF8.GetBytes("x " + mixed + " y"), "utf8", hits);
            ScanBytes([0x4D, .. Encoding.Unicode.GetBytes("a" + mixed + "b")], "utf16-odd", hits);
            ScanBytes(Encoding.Unicode.GetBytes(mixed), "utf16", hits);
            ScanName("folder/" + mixed + ".png", "name", hits);
            Assert.Contains(hits, h => h.StartsWith("utf8:"));
            Assert.Contains(hits, h => h.StartsWith("utf16-odd:"));
            Assert.Contains(hits, h => h.StartsWith("utf16:"));
            Assert.Contains(hits, h => h.StartsWith("name:"));
        }
        var clean = new List<string>();
        ScanBytes(Encoding.UTF8.GetBytes("llmfit fits models to this PC"), "clean", clean);
        Assert.Empty(clean);
        // Whole-word matching for names: a longer word that starts with the name is not a hit, a path segment is.
        Assert.Equal(-1, IndexOfWord("zednamex/model"u8.ToArray(), "zedname", 1));
        Assert.True(IndexOfWord(Encoding.UTF8.GetBytes(@"c:\users\zedname\.cargo"), "zedname", 1) >= 0);
        Assert.True(IndexOfWord(Encoding.Unicode.GetBytes(@"C:\Users\ZedName\x"), "zedname", 2) >= 0);
    }

    // ---- The scanner ----

    private static void ScanFile(string file, string root, List<string> hits)
    {
        var rel = Path.GetRelativePath(root, file);
        ScanName(rel, rel, hits);
        var bytes = File.ReadAllBytes(file);
        ScanBytes(bytes, rel, hits);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (OtherAppImageHashes.Contains(hash)) hits.Add($"{rel}: is a copy of the other app's icon or logo");
    }

    private static void ScanName(string name, string where, List<string> hits)
    {
        var bytes = Encoding.UTF8.GetBytes(name.ToLowerInvariant());
        foreach (var n in Needles)
            if (IndexOf(bytes, n, 1, 0) >= 0) hits.Add($"{where}: file name holds a needle");
    }

    private static void ScanBytes(byte[] bytes, string where, List<string> hits)
    {
        foreach (var n in Needles)
        {
            if (IndexOf(bytes, n, 1, 0) >= 0) hits.Add($"{where}: needle {n.Length} chars as UTF-8");
            if (IndexOf(bytes, n, 2, 0) >= 0 || IndexOf(bytes, n, 2, 1) >= 0) hits.Add($"{where}: needle {n.Length} chars as UTF-16LE");
        }
    }

    /// <summary>Finds lower-case ASCII <paramref name="needle"/> in <paramref name="hay"/>, ignoring ASCII case.
    /// <paramref name="stride"/> 1 = one byte per character (ASCII and UTF-8); 2 = UTF-16LE (each character followed by
    /// a zero byte), starting at even or odd offsets by <paramref name="phase"/>.</summary>
    internal static int IndexOf(byte[] hay, string needle, int stride, int phase)
    {
        var span = needle.Length * stride;
        var first = (byte)needle[0];
        for (var i = phase; i + span <= hay.Length; i += stride)
        {
            if (Fold(hay[i]) != first) continue;
            var ok = true;
            for (var k = 0; k < needle.Length && ok; k++)
            {
                ok = Fold(hay[i + k * stride]) == (byte)needle[k] && (stride == 1 || hay[i + k * stride + 1] == 0);
            }
            if (ok) return i;
        }
        return -1;
    }

    /// <summary>As <see cref="IndexOf"/>, but only where the match is a whole word: the characters just before and after
    /// it are not ASCII letters or digits.</summary>
    internal static int IndexOfWord(byte[] hay, string needle, int stride)
    {
        for (var phase = 0; phase < stride; phase++)
        {
            var from = phase;
            while (true)
            {
                var i = IndexOfFrom(hay, needle, stride, from);
                if (i < 0) break;
                var before = i - stride >= 0 ? hay[i - stride] : (byte)' ';
                var afterAt = i + needle.Length * stride;
                var after = afterAt < hay.Length ? hay[afterAt] : (byte)' ';
                if (!IsWordByte(before) && !IsWordByte(after)) return i;
                from = i + stride;
            }
        }
        return -1;
    }

    private static int IndexOfFrom(byte[] hay, string needle, int stride, int from)
    {
        var span = needle.Length * stride;
        for (var i = from; i + span <= hay.Length; i += stride)
        {
            var ok = true;
            for (var k = 0; k < needle.Length && ok; k++)
                ok = Fold(hay[i + k * stride]) == (byte)needle[k] && (stride == 1 || hay[i + k * stride + 1] == 0);
            if (ok) return i;
        }
        return -1;
    }

    private static bool IsWordByte(byte b) => b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9';

    private static byte Fold(byte b) => b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;

    // ---- Where to look ----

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
    /// the engine exe is built or fetched on each machine and holds that machine's build paths).</summary>
    private static Func<string, bool> IsCommitted(string root) => f =>
    {
        var rel = Path.GetRelativePath(root, f);
        return !rel.StartsWith("engine" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
               || string.Equals(rel, Path.Combine("engine", "engine.json"), StringComparison.OrdinalIgnoreCase);
    };
}
