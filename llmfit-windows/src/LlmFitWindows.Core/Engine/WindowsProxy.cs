using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// The proxy set in Windows, for the llmfit calls that go online. Browsers use it by themselves; llmfit reads a proxy only
/// from environment variables. Windows is asked again for each such call, because a laptop changes its network, on a thread
/// of its own: a PAC file comes from the network and can take long. "Automatically detect settings" alone is on for nearly
/// every PC and is not followed. The address of the proxy is never logged.
/// </summary>
internal sealed class WindowsProxy
{
    /// <summary>The variables llmfit's web library (ureq 3.5.2) reads, in its order. Windows does not tell capital letters
    /// apart, so these are all spellings.</summary>
    internal static readonly IReadOnlyList<string> Variables = ["ALL_PROXY", "HTTPS_PROXY", "HTTP_PROXY"];

    /// <summary>Never through the proxy: Ollama, LM Studio and the app's own server on this PC. ureq compares whole names
    /// without trimming, and an IPv6 address in a URL has brackets.</summary>
    internal const string ThisPc = "localhost,127.0.0.1,::1,[::1]";

    private static readonly Uri HuggingFace = new("https://huggingface.co/");
    private static readonly TimeSpan DefaultPatience = TimeSpan.FromSeconds(5);

    private readonly Func<Uri, string?> _find;
    private readonly Func<string, string?> _variable;
    private readonly SlowFolder _worker;
    private volatile string? _address;

    public WindowsProxy() : this(WindowsProxySettings.Find, Environment.GetEnvironmentVariable, DefaultPatience) { }

    /// <param name="find">The proxy for an address as "http://host:port", or null for none. May take long.</param>
    /// <param name="variable">Reads an environment variable of the app, which llmfit inherits.</param>
    internal WindowsProxy(Func<Uri, string?> find, Func<string, string?> variable, TimeSpan patience)
    {
        _find = find;
        _variable = variable;
        _worker = new SlowFolder(atOnce: 2, patience);
    }

    /// <summary>True for the calls that reach the internet: a catalogue update, hf-search, and download with its list.</summary>
    internal static bool GoesOnline(LlmFitInvocation invocation) => invocation.Kind switch
    {
        LlmFitCommandKind.HfSearch or LlmFitCommandKind.Download => true,
        LlmFitCommandKind.Update => !invocation.Flags.Contains("--clear") && !invocation.Flags.Contains("--status"),
        _ => false,
    };

    /// <summary>Asks Windows before an online call. Without an answer in time the call goes on without a proxy, as it did
    /// before. Never throws: a cancelled caller finds out at its next step.</summary>
    public async Task LookAsync(LlmFitInvocation invocation, CancellationToken ct)
    {
        if (!GoesOnline(invocation) || HasOwnProxy()) return;
        try { _address = await _worker.RunAsync(() => _find(HuggingFace), "", ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _address = null; }
    }

    /// <summary>Adds the proxy that the last look found to the environment of an online call.</summary>
    public void AddTo(IDictionary<string, string?> env, LlmFitInvocation invocation)
    {
        if (_address is not { } address || !GoesOnline(invocation) || HasOwnProxy()) return;
        env["HTTPS_PROXY"] = address;
        env["HTTP_PROXY"] = address;
        var own = _variable("NO_PROXY")?.Trim().TrimEnd(',');
        env["NO_PROXY"] = string.IsNullOrEmpty(own) ? ThisPc : own + "," + ThisPc;
    }

    /// <summary>A proxy that the user or the company set for programs like llmfit wins.</summary>
    private bool HasOwnProxy() => Variables.Any(name => !string.IsNullOrWhiteSpace(_variable(name)));
}

/// <summary>Reads the proxy settings of the Windows user (also those from group policy) with WinHTTP.</summary>
internal static class WindowsProxySettings
{
    /// <summary>The proxy Windows gives programs for this address: from the PAC file if one is set, else the fixed one.</summary>
    public static string? Find(Uri address)
    {
        if (!WinHttpGetIEProxyConfigForCurrentUser(out var settings)) return null;
        var pac = Take(settings.lpszAutoConfigUrl);
        var servers = Take(settings.lpszProxy);
        var bypass = Take(settings.lpszProxyBypass);
        if (!string.IsNullOrWhiteSpace(pac) && TryPac(pac.Trim(), address, out var fromPac)) return fromPac;
        return Fixed(servers, bypass, address);
    }

    /// <summary>False when the PAC file could not be read or run. Null with true means "no proxy for this address".</summary>
    internal static bool TryPac(string pac, Uri address, out string? proxy)
    {
        proxy = null;
        var session = WinHttpOpen(null, WINHTTP_ACCESS_TYPE_NO_PROXY, null, null, 0);
        if (session == IntPtr.Zero) return false;
        try
        {
            var options = new WINHTTP_AUTOPROXY_OPTIONS { dwFlags = WINHTTP_AUTOPROXY_CONFIG_URL, lpszAutoConfigUrl = pac };
            var found = WinHttpGetProxyForUrl(session, address.AbsoluteUri, ref options, out var info);
            if (!found && Marshal.GetLastPInvokeError() == ERROR_WINHTTP_LOGIN_FAILURE)
            {
                options.fAutoLogonIfChallenged = true; // the server of the PAC file wants the Windows sign-in
                found = WinHttpGetProxyForUrl(session, address.AbsoluteUri, ref options, out info);
            }
            if (!found) return false;
            var servers = Take(info.lpszProxy);
            var bypass = Take(info.lpszProxyBypass);
            if (info.dwAccessType == WINHTTP_ACCESS_TYPE_NAMED_PROXY) proxy = Fixed(servers, bypass, address);
            return true;
        }
        finally { WinHttpCloseHandle(session); }
    }

    /// <summary>The proxy for <paramref name="address"/> out of Windows' list, "host:port" or "http=a:80;https=b:81", unless
    /// the address is on the list of exceptions. Null when there is none, or only a SOCKS proxy.</summary>
    internal static string? Fixed(string? servers, string? bypass, Uri address)
    {
        if (string.IsNullOrWhiteSpace(servers) || Words(bypass).Any(entry => IsFor(entry, address))) return null;
        var entries = Words(servers).Select(s => s.Split('=', 2)).ToList();
        var server = entries.FirstOrDefault(e => e.Length == 2 && e[0].Equals(address.Scheme, StringComparison.OrdinalIgnoreCase))?[1]
                     ?? entries.FirstOrDefault(e => e.Length == 1)?[0];
        if (string.IsNullOrWhiteSpace(server)) return null;
        if (!Uri.TryCreate(server.Contains("://", StringComparison.Ordinal) ? server : "http://" + server, UriKind.Absolute, out var proxy)
            || proxy.Scheme is not ("http" or "https") || proxy.Host.Length == 0) return null;
        return $"{proxy.Scheme}://{proxy.Host}:{proxy.Port}";
    }

    private static string[] Words(string? list) => (list ?? "").Split([';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>An exception as Windows writes it: a host name with "*", and "https://" or a port if it is only for those.</summary>
    private static bool IsFor(string entry, Uri address)
    {
        var pattern = "^" + Regex.Escape(entry).Replace(@"\*", ".*", StringComparison.Ordinal) + "$";
        return new[] { address.Host, $"{address.Host}:{address.Port}", $"{address.Scheme}://{address.Host}", $"{address.Scheme}://{address.Host}:{address.Port}" }
            .Any(form => Regex.IsMatch(form, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    /// <summary>The text Windows gave, which the caller has to free.</summary>
    private static string? Take(IntPtr text)
    {
        if (text == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(text); }
        finally { Marshal.FreeHGlobal(text); }
    }

    private const uint WINHTTP_ACCESS_TYPE_NO_PROXY = 1;
    private const uint WINHTTP_ACCESS_TYPE_NAMED_PROXY = 3;
    private const uint WINHTTP_AUTOPROXY_CONFIG_URL = 2;
    private const int ERROR_WINHTTP_LOGIN_FAILURE = 12015;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINHTTP_CURRENT_USER_IE_PROXY_CONFIG
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fAutoDetect;
        public IntPtr lpszAutoConfigUrl;
        public IntPtr lpszProxy;
        public IntPtr lpszProxyBypass;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINHTTP_AUTOPROXY_OPTIONS
    {
        public uint dwFlags;
        public uint dwAutoDetectFlags;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszAutoConfigUrl;
        public IntPtr lpvReserved;
        public uint dwReserved;
        [MarshalAs(UnmanagedType.Bool)] public bool fAutoLogonIfChallenged;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINHTTP_PROXY_INFO
    {
        public uint dwAccessType;
        public IntPtr lpszProxy;
        public IntPtr lpszProxyBypass;
    }

    [DllImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpGetIEProxyConfigForCurrentUser(out WINHTTP_CURRENT_USER_IE_PROXY_CONFIG config);

    [DllImport("winhttp.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr WinHttpOpen(string? agent, uint accessType, string? proxy, string? bypass, uint flags);

    [DllImport("winhttp.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpGetProxyForUrl(IntPtr session, string url, ref WINHTTP_AUTOPROXY_OPTIONS options, out WINHTTP_PROXY_INFO info);

    [DllImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpCloseHandle(IntPtr handle);
}
