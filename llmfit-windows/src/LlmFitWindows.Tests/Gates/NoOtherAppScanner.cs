using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LlmFitWindows.Tests.Gates;

/// <summary>One file, or one entry inside an archive, to scan. <see cref="Where"/> names it in a hit
/// ("licenses\a.zip!inner/b.txt"); <see cref="Name"/> is its own path or entry name.</summary>
internal sealed record ScanItem(string Where, string Name, byte[] Bytes);

/// <summary>The gate 7 scanner: the other app's names (contiguous bytes, and split across string joins or line
/// breaks in text files), its image files by SHA-256, and personal data (home folder paths and the current user,
/// machine and domain names). Archives are opened and scanned entry by entry, nested archives too.
/// <para>The needles are built at run time from reversed text, so this file never matches itself.</para></summary>
internal static class NoOtherAppScanner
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
        // The nine single images inside that app icon (16, 20, 24, 32, 40, 48, 64, 128 and 256 px), which is how an
        // exe stores an icon (RT_ICON) and how a re-packed .ico would carry them.
        "38f60f7605cd2e63125bccc7f5e5c85cec630c07bea2dc1de50d510216d238b2",
        "2e932f0626dbac32c323340af1e511ed486040c17f73c3f39fa25ab325914d06",
        "41f0ff5342d9829eec5ae79748a89282aac87b20f72e9bf68a4bc24f4273f01b",
        "90db745df9957a423f288f12d25f809f56e34d61939e3248328950847cbaa4de",
        "f093de58e2c8f6cb7029fe904ed2ceac4b4e2340dd743af74b6402a613dc9c9e",
        "74e51f798c980eb5ff5f834bc2867318ba59836ca327fd57495caf6d00559fbb",
        "6fe2aede592ad20404e47649bfd91971f16d4ee2a58f22ed001248f9dcdab99f",
        "0b17fd810b51b27b26880139720b43e81c52fb84cd714683c97ccb2facce624e",
        "6514a146b463fc9adeea25294c19d6750c399f08badf033138bf5d34a434ce0d",
    };

    /// <summary>How deep archives inside archives are opened.</summary>
    internal const int MaxArchiveDepth = 4;

    /// <summary>Files read as text for the split-name check (string joins and line breaks removed first).</summary>
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".xaml", ".json", ".md", ".ps1", ".psm1", ".psd1", ".xml", ".csproj", ".props", ".targets", ".slnx",
        ".sln", ".txt", ".resw", ".resx", ".yml", ".yaml", ".html", ".htm", ".js", ".css", ".manifest", ".config",
        ".editorconfig", ".gitignore", ".gitattributes", ".toml", ".rs", ".py", ".sh", ".bat", ".cmd", ".svg", ".csv",
    };

    // ---- Walking files and archives ----

    /// <summary>Calls <paramref name="visit"/> for <paramref name="item"/> and, when its bytes are a zip archive (zip,
    /// nupkg, msix, docx and the like, found by content, not by name), for every entry inside it, recursively. A file
    /// that looks like an archive but does not open is reported through <paramref name="broken"/>.</summary>
    internal static void Visit(ScanItem item, Action<ScanItem> visit, Action<string> broken, int depth = 0)
    {
        visit(item);
        if (!IsZip(item.Bytes)) return;
        if (depth >= MaxArchiveDepth) { broken($"{item.Where}: archives nested more than {MaxArchiveDepth} deep"); return; }
        ZipArchive archive;
        try { archive = new ZipArchive(new MemoryStream(item.Bytes, writable: false), ZipArchiveMode.Read); }
        catch (InvalidDataException ex) { broken($"{item.Where}: looks like an archive but does not open ({ex.Message})"); return; }
        using (archive)
        {
            foreach (var e in archive.Entries)
            {
                byte[] bytes;
                try
                {
                    using var ms = new MemoryStream();
                    using (var s = e.Open()) s.CopyTo(ms);
                    bytes = ms.ToArray();
                }
                catch (InvalidDataException ex) { broken($"{item.Where}!{e.FullName}: cannot be read ({ex.Message})"); continue; }
                Visit(new ScanItem($"{item.Where}!{e.FullName}", e.FullName, bytes), visit, broken, depth + 1);
            }
        }
    }

    internal static bool IsZip(byte[] b) => b.Length >= 4 && b[0] == 0x50 && b[1] == 0x4B && b[2] == 0x03 && b[3] == 0x04;

    // ---- The other app ----

    /// <summary>Every trace of the other app in one item: its name in the item's name, in its bytes (UTF-8 and
    /// UTF-16LE), split across joins or line breaks when the item is a text file, and a byte copy of its images.</summary>
    internal static IEnumerable<string> OtherAppHits(ScanItem item, IReadOnlySet<string>? imageHashes = null)
    {
        var nameBytes = Encoding.UTF8.GetBytes(item.Name.ToLowerInvariant());
        foreach (var n in Needles)
        {
            if (IndexOf(nameBytes, n, 1, 0) >= 0) yield return $"{item.Where}: the name holds a needle";
            if (IndexOf(item.Bytes, n, 1, 0) >= 0) yield return $"{item.Where}: needle {n.Length} chars as UTF-8";
            if (IndexOf(item.Bytes, n, 2, 0) >= 0 || IndexOf(item.Bytes, n, 2, 1) >= 0)
                yield return $"{item.Where}: needle {n.Length} chars as UTF-16LE";
        }
        if (IsText(item.Name))
        {
            var joined = Joined(DecodeText(item.Bytes));
            foreach (var n in Needles)
                if (joined.Contains(n, StringComparison.Ordinal)) yield return $"{item.Where}: needle {n.Length} chars once joins and line breaks are removed";
        }
        var hashes = imageHashes ?? OtherAppImageHashes;
        var hash = Convert.ToHexString(SHA256.HashData(item.Bytes));
        if (hashes.Contains(hash)) yield return $"{item.Where}: is a copy of the other app's icon or logo";
        foreach (var (what, image) in IconImages(item.Bytes))
            if (hashes.Contains(Convert.ToHexString(SHA256.HashData(image))))
                yield return $"{item.Where}: {what} is a copy of one of the other app's icon images";
    }

    /// <summary>The single images inside an .ico file or inside an exe or dll's icon resources (RT_ICON). Windows
    /// stores each image of an .ico byte for byte as one RT_ICON resource, so these hashes match the .ico's images.
    /// Anything that is not a well-formed icon or PE file gives nothing.</summary>
    internal static IEnumerable<(string What, byte[] Image)> IconImages(byte[] b)
    {
        var found = new List<(string, byte[])>();
        try
        {
            if (b.Length >= 6 && U16(b, 0) == 0 && U16(b, 2) == 1) IcoImages(b, found);
            else if (b.Length >= 0x40 && b[0] == (byte)'M' && b[1] == (byte)'Z') PeIconImages(b, found);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // A file that only looks like an icon or a PE file: whatever was found before the bad offset still counts.
        }
        return found;
    }

    private static void IcoImages(byte[] b, List<(string, byte[])> found)
    {
        int count = U16(b, 4);
        for (var i = 0; i < count; i++)
        {
            var e = 6 + 16 * i;
            var size = (int)U32(b, e + 8);
            var offset = (int)U32(b, e + 12);
            if (size <= 0 || offset < 0 || offset + size > b.Length) continue;
            found.Add(($"icon image {i + 1}", b[offset..(offset + size)]));
        }
    }

    private static void PeIconImages(byte[] b, List<(string, byte[])> found)
    {
        const int RtIcon = 3;
        var pe = (int)U32(b, 0x3C);
        if (pe <= 0 || pe + 24 > b.Length || U32(b, pe) != 0x00004550) return;
        int sections = U16(b, pe + 6), optionalSize = U16(b, pe + 20);
        var optional = pe + 24;
        var magic = U16(b, optional);
        var dirs = optional + (magic == 0x20B ? 112 : magic == 0x10B ? 96 : -1);
        if (dirs < optional) return;
        var resourceRva = U32(b, dirs + 2 * 8);
        if (resourceRva == 0) return;
        var table = optional + optionalSize;
        int Offset(uint rva)
        {
            for (var s = 0; s < sections; s++)
            {
                var h = table + 40 * s;
                uint va = U32(b, h + 12), raw = Math.Max(U32(b, h + 8), U32(b, h + 16)), ptr = U32(b, h + 20);
                if (rva >= va && rva < va + raw) return checked((int)(rva - va + ptr));
            }
            return -1;
        }
        var root = Offset(resourceRva);
        if (root < 0) return;
        IEnumerable<(uint Id, uint Data)> Entries(int dir)
        {
            int n = U16(b, dir + 12) + U16(b, dir + 14);
            for (var i = 0; i < n; i++) yield return (U32(b, dir + 16 + 8 * i), U32(b, dir + 20 + 8 * i));
        }
        const uint Sub = 0x80000000;
        foreach (var type in Entries(root))
        {
            if (type.Id != RtIcon || (type.Data & Sub) == 0) continue;
            foreach (var name in Entries(root + (int)(type.Data & ~Sub)))
            {
                if ((name.Data & Sub) == 0) continue;
                foreach (var lang in Entries(root + (int)(name.Data & ~Sub)))
                {
                    if ((lang.Data & Sub) != 0) continue;
                    var entry = root + (int)lang.Data;
                    var at = Offset(U32(b, entry));
                    var size = (int)U32(b, entry + 4);
                    if (at < 0 || size <= 0 || at + size > b.Length) continue;
                    found.Add(($"icon resource {name.Id & ~Sub}", b[at..(at + size)]));
                }
            }
        }
    }

    private static ushort U16(byte[] b, int at) => BitConverter.ToUInt16(b, at);
    private static uint U32(byte[] b, int at) => BitConverter.ToUInt32(b, at);

    internal static bool IsText(string name) => TextExtensions.Contains(Path.GetExtension(name));

    internal static string DecodeText(byte[] b)
    {
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        return Encoding.UTF8.GetString(b);
    }

    private static readonly Regex StringJoin = new(@"[""'`]\s*[+&]\s*[$@]{0,2}[""'`]", RegexOptions.CultureInvariant);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Lower case, with string joins ("ab" + "cd", 'ab' + 'cd', "ab" &amp; "cd") and all white space removed,
    /// so a name split across a join or a line break reads as one word.</summary>
    internal static string Joined(string text) => Whitespace.Replace(StringJoin.Replace(text.ToLowerInvariant(), ""), "");

    // ---- Personal data ----

    /// <summary>Home folder segments that name no person.</summary>
    private static readonly string[] NotAPerson =
        ["public", "default", "default user", "all users", "user", "username", "yourname", "your name", "you", "me", "name", "example"];

    /// <summary>A home folder path: C:\Users\&lt;name&gt; and its other spellings (C:\\Users\\, C:/Users/, \Users\,
    /// /c/Users/, /Users/, /home/). A segment that is a placeholder (&lt;you&gt;, %USERNAME%, {user}, $env:USERNAME)
    /// does not match.</summary>
    private static readonly Regex HomePathPattern = new(
        @"(?:(?<![a-z0-9])(?<drive>[a-z]:)(?:\\{1,2}|/)|(?<![a-z0-9._~/\\-])/(?:[a-z]/)?|(?<![a-z0-9._~:/\\-])\\{1,2})(?:users|home)(?:\\{1,2}|/)(?<seg>[^\\/\x00-\x1f""'<>|:*?%{}$&\[\]()=,;`\uFFFF]{1,64})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Which home folder paths count as personal data.</summary>
    internal enum HomePathRule
    {
        /// <summary>Anyone's home folder (our own sources and fixtures: nothing there should name a person's folder).</summary>
        Anyone,
        /// <summary>Paths a build on some PC leaves behind: any Windows drive path into a person's folder, any home path
        /// holding one of the given words (the login), and any home path into .cargo, .rustup or .nuget. Unix home
        /// paths of other people are allowed here: llmfit embeds its community benchmark rows, which quote the
        /// submitters' own model paths (for example /home/&lt;name&gt;/.cache/llmfit/models), and those are public
        /// upstream data, not ours.</summary>
        BuildPaths,
        /// <summary>For llmfit.exe: any Windows drive home path is flagged except inside a known upstream community
        /// benchmark <c>commandSnippet</c> record (which quotes a submitter's example command). Any home path holding
        /// the login or into .cargo, .rustup or .nuget is always flagged.</summary>
        EngineData,
    }

    /// <summary>Build accounts that name no person: Microsoft builds its Windows App SDK binaries in containers under
    /// the first, and GitHub's build machines, which build the llmfit releases, use the second.</summary>
    private static readonly string[] KnownBuildAccounts = ["containeradministrator", "runneradmin"];

    private static readonly string[] BuildFolders = [".cargo", ".rustup", ".nuget"];

    /// <summary>Personal data in one item: home folder paths by <paramref name="rule"/> (UTF-8 and UTF-16LE),
    /// <paramref name="wordsInBytes"/> as whole words in the bytes, <paramref name="wordsInNames"/> as whole words
    /// in the item's name, and any explicit <paramref name="explicitPaths"/> (such as the builder profile or checkout
    /// path) in all slash/escaping spellings.</summary>
    internal static IEnumerable<string> PersonalHits(ScanItem item, IReadOnlyList<string> wordsInBytes, IReadOnlyList<string> wordsInNames,
        HomePathRule rule = HomePathRule.Anyone, IReadOnlyList<string>? login = null, IReadOnlyList<string>? explicitPaths = null)
    {
        var name = Encoding.UTF8.GetBytes(item.Name.ToLowerInvariant());
        foreach (var w in wordsInNames)
            if (IndexOfWord(name, w, 1) >= 0) yield return $"{item.Where}: a user or machine name in the file name";
        foreach (var w in wordsInBytes)
        {
            if (IndexOfWord(item.Bytes, w, 1) >= 0) yield return $"{item.Where}: a user or machine name (UTF-8)";
            if (IndexOfWord(item.Bytes, w, 2) >= 0) yield return $"{item.Where}: a user or machine name (UTF-16LE)";
        }
        if (explicitPaths is { Count: > 0 })
        {
            foreach (var variant in explicitPaths.SelectMany(PathVariants).Distinct(StringComparer.Ordinal))
            {
                if (IndexOfPath(name, variant, 1) >= 0)
                {
                    yield return $"{item.Where}: a builder or checkout path in the file name";
                    break;
                }
                if (IndexOfPath(item.Bytes, variant, 1) >= 0)
                {
                    yield return $"{item.Where}: a builder or checkout path (UTF-8)";
                    break;
                }
                if (IndexOfPath(item.Bytes, variant, 2) >= 0)
                {
                    yield return $"{item.Where}: a builder or checkout path (UTF-16LE)";
                    break;
                }
            }
        }
        foreach (var path in HomePaths(item.Bytes).Where(p => Counts(p, rule, login)).Select(p => p.Text).Distinct(StringComparer.OrdinalIgnoreCase))
            yield return $"{item.Where}: a home folder path ({path})";
        foreach (var path in HomePaths(name).Where(p => Counts(p, rule, login)).Select(p => p.Text).Distinct(StringComparer.OrdinalIgnoreCase))
            yield return $"{item.Where}: a home folder path in the file name ({path})";
    }

    private static bool Counts(HomePath p, HomePathRule rule, IReadOnlyList<string>? login)
    {
        if (rule == HomePathRule.Anyone) return true;
        var seg = p.Segment.ToLowerInvariant();
        if (KnownBuildAccounts.Contains(seg)) return false;
        if (login is not null && login.Any(l => seg == l || seg.StartsWith(l + " ", StringComparison.Ordinal))) return true;
        if (BuildFolders.Any(f => p.After.StartsWith(f, StringComparison.OrdinalIgnoreCase))) return true;
        if (rule == HomePathRule.BuildPaths) return p.Windows;
        // EngineData: flag any Windows drive home path unless it sits inside an upstream community benchmark commandSnippet.
        if (!p.Windows) return false;
        return !p.Before.Contains("commandSnippet", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One home folder path found: "users\&lt;segment&gt;", whether it has a drive letter (C:\Users\...),
    /// the short prefix just before the match, and the start of the path after the segment (".cargo\registry\...").</summary>
    internal sealed record HomePath(string Text, string Segment, bool Windows, string Before, string After);

    /// <summary>Home folder paths of a person in <paramref name="bytes"/>. Looks at every "users" or "home" (ASCII case
    /// ignored) as UTF-8 and as UTF-16LE at both byte phases, and reads a short window around it.</summary>
    internal static IEnumerable<HomePath> HomePaths(byte[] bytes)
    {
        foreach (var key in (string[])["users", "home"])
            for (var stride = 1; stride <= 2; stride++)
                for (var phase = 0; phase < stride; phase++)
                {
                    var from = phase;
                    while (true)
                    {
                        var i = IndexOfFrom(bytes, key, stride, from);
                        if (i < 0) break;
                        from = i + stride;
                        var window = Window(bytes, i, stride, before: 32, after: key.Length + 2 + 64 + 16);
                        foreach (Match m in HomePathPattern.Matches(window.Text))
                        {
                            if (m.Index > window.KeyAt || m.Index + m.Length <= window.KeyAt) continue;
                            var seg = m.Groups["seg"].Value.Trim().TrimEnd('.');
                            if (seg.Length == 0 || seg.All(c => c is '.' or ' ')) continue;
                            var lower = seg.ToLowerInvariant();
                            if (NotAPerson.Any(a => lower == a || lower.StartsWith(a + " ", StringComparison.Ordinal))) continue;
                            var before = window.Text[..m.Index];
                            var after = window.Text[(m.Index + m.Length)..].TrimStart('\\', '/');
                            yield return new HomePath($"{key}\\{seg}", seg, m.Groups["drive"].Success, before, after);
                        }
                    }
                }
    }

    /// <summary>The characters around byte offset <paramref name="at"/>, one byte per character (stride 1) or one
    /// UTF-16LE unit with a zero high byte per character (stride 2); anything else ends the window.</summary>
    private static (string Text, int KeyAt) Window(byte[] b, int at, int stride, int before, int after)
    {
        var head = new StringBuilder();
        for (var k = 1; k <= before; k++)
        {
            var j = at - k * stride;
            if (j < 0 || (stride == 2 && b[j + 1] != 0)) break;
            head.Insert(0, (char)b[j]);
        }
        var tail = new StringBuilder();
        for (var k = 0; k < after; k++)
        {
            var j = at + k * stride;
            if (j + stride > b.Length || (stride == 2 && b[j + 1] != 0)) break;
            tail.Append((char)b[j]);
        }
        return (head.ToString() + tail, head.Length);
    }

    /// <summary>The words that name this user and this PC: the login, the machine name and the domain (when it is not
    /// a workgroup or the machine itself). Three letters or more, lower case.</summary>
    internal static IReadOnlyList<string> ThisUserAndMachine(bool includeUser = true) =>
        new[] { includeUser ? Environment.UserName : null, Environment.MachineName, Environment.UserDomainName }
            .Where(n => !string.IsNullOrWhiteSpace(n) && n.Length >= 3 && !string.Equals(n, "WORKGROUP", StringComparison.OrdinalIgnoreCase))
            .Select(n => n!.ToLowerInvariant()).Distinct().ToList();

    /// <summary>Resolved builder profile and checkout paths to scan explicitly (catches non-standard profile roots
    /// like <c>D:\Profiles\name</c> and checkout roots anywhere on disk).</summary>
    internal static IReadOnlyList<string> BuilderAndCheckoutPaths(string? checkoutRoot = null)
    {
        string?[] candidates =
        [
            Environment.GetEnvironmentVariable("LLMFIT_WINDOWS_GATE7_PROFILE"),
            Environment.GetEnvironmentVariable("USERPROFILE"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetEnvironmentVariable("LLMFIT_WINDOWS_GATE7_CHECKOUT"),
            checkoutRoot,
        ];
        var list = new List<string>();
        foreach (var raw in candidates)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try { full = Path.GetFullPath(raw.Trim()).TrimEnd('\\', '/'); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (full.Length < 6) continue;
            if (!list.Contains(full, StringComparer.OrdinalIgnoreCase)) list.Add(full);
        }
        return list;
    }

    /// <summary>The ASCII lowercase path spellings of <paramref name="path"/>: single backslash, JSON double backslash,
    /// forward slash, and Git-Bash <c>/x/...</c> when drive-rooted.</summary>
    internal static IEnumerable<string> PathVariants(string path)
    {
        var clean = path.Trim().TrimEnd('\\', '/');
        if (clean.Length < 6) yield break;
        var back = clean.Replace('/', '\\').ToLowerInvariant();
        yield return back;
        yield return back.Replace("\\", "\\\\", StringComparison.Ordinal);
        var fwd = back.Replace('\\', '/');
        yield return fwd;
        if (fwd.Length >= 3 && fwd[1] == ':' && fwd[2] == '/' && fwd[0] is >= 'a' and <= 'z')
            yield return "/" + fwd[0] + fwd[2..];
    }

    /// <summary>Finds an explicit path variant with a non-word boundary at the end (so <c>D:\Profiles\demo</c> does
    /// not match <c>D:\Profiles\demo2</c>).</summary>
    private static int IndexOfPath(byte[] hay, string variant, int stride)
    {
        for (var phase = 0; phase < stride; phase++)
        {
            var from = phase;
            while (true)
            {
                var i = IndexOfFrom(hay, variant, stride, from);
                if (i < 0) break;
                var afterAt = i + variant.Length * stride;
                var after = afterAt < hay.Length ? hay[afterAt] : (byte)' ';
                if (!IsWordByte(after)) return i;
                from = i + stride;
            }
        }
        return -1;
    }

    // ---- Byte search ----

    /// <summary>Finds lower-case ASCII <paramref name="needle"/> in <paramref name="hay"/>, ignoring ASCII case.
    /// <paramref name="stride"/> 1 = one byte per character (ASCII and UTF-8); 2 = UTF-16LE (each character followed by
    /// a zero byte), starting at even or odd offsets by <paramref name="phase"/>.</summary>
    internal static int IndexOf(byte[] hay, string needle, int stride, int phase) => IndexOfFrom(hay, needle, stride, phase);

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
        var first = (byte)needle[0];
        for (var i = from; i + span <= hay.Length; i += stride)
        {
            if (Fold(hay[i]) != first) continue;
            var ok = true;
            for (var k = 0; k < needle.Length && ok; k++)
                ok = Fold(hay[i + k * stride]) == (byte)needle[k] && (stride == 1 || hay[i + k * stride + 1] == 0);
            if (ok) return i;
        }
        return -1;
    }

    private static bool IsWordByte(byte b) => b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9';

    private static byte Fold(byte b) => b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;
}
