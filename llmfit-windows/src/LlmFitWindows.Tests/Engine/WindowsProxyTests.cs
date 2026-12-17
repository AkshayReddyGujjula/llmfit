using System.Net;
using System.Net.Sockets;
using System.Text;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.Pages.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>A company PC whose proxy is set only in Windows: llmfit reads a proxy only from environment variables. No test
/// reads or changes the proxy settings of this PC.</summary>
[Collection(ProcessCollection.Name)]
public sealed class WindowsProxyTests
{
    private const string Address = "http://proxy.example:8080";
    private static readonly Uri HuggingFace = new("https://huggingface.co/");
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private static Func<string, string?> Env(params (string Name, string Value)[] set) =>
        name => set.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    private static FakeEngine Logging()
    {
        var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, log_env = new[] { "HTTPS_PROXY", "HTTP_PROXY", "NO_PROXY" }, steps = Array.Empty<object>(), exit = 0 });
        return fake;
    }

    private static async Task RunAsync(EngineHost host, LlmFitInvocation invocation)
    {
        var start = await host.Long.TryStartAsync(invocation);
        Assert.True(start.Started, start.Reason);
        await start.Command!.Completion;
    }

    [Fact]
    public async Task OnlyCallsThatGoOnline_GetTheProxy_AndNeverForThisPc()
    {
        using var fake = Logging();
        using var host = fake.Host(proxy: new WindowsProxy(_ => Address, Env(("NO_PROXY", "intranet.example, nas.local ,")), Long));
        bool Passed()
        {
            var lines = fake.LogLines();
            File.Delete(fake.LogFile);
            Assert.NotEmpty(lines);
            if (!lines.Contains("ENV HTTPS_PROXY=" + Address)) return false;
            Assert.Contains("ENV HTTP_PROXY=" + Address, lines);
            Assert.Contains("ENV NO_PROXY=intranet.example,nas.local,localhost,127.0.0.1,::1,[::1]", lines);
            return true;
        }

        await RunAsync(host, LlmFitCommands.Update());
        Assert.True(Passed());
        await RunAsync(host, LlmFitCommands.Download(new DownloadOptions { Model = "a/b", List = true }));
        Assert.True(Passed());
        await host.Client.HfSearchAsync("qwen");
        Assert.True(Passed());

        await RunAsync(host, LlmFitCommands.Update(new UpdateOptions { Clear = true }));
        Assert.False(Passed());
        await host.Client.SystemAsync();
        Assert.False(Passed());
        Assert.DoesNotContain("HTTPS_PROXY", host.Defaults.Environment.Keys);
    }

    [Theory]
    [InlineData("all_proxy")]
    [InlineData("HTTPS_PROXY")]
    [InlineData("http_proxy")]
    public async Task AProxyVariableOfThisPc_Wins_AndWindowsIsNotAsked(string name)
    {
        var asked = 0;
        var proxy = new WindowsProxy(_ => { asked++; return Address; }, Env((name, "http://own:1")), Long);
        Assert.Null(await proxy.LookAsync(LlmFitCommands.Update(), CancellationToken.None));
        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task WithoutAProxy_TheEnvironmentStaysAsItIs()
    {
        var proxy = new WindowsProxy(_ => null, Env(), Long);
        Assert.Null(await proxy.LookAsync(LlmFitCommands.Update(), CancellationToken.None));
        var env = new Dictionary<string, string?>();
        proxy.AddTo(env, LlmFitCommands.Update());
        Assert.Empty(env);
    }

    /// <summary>A search beside an update: the one without an answer must not take the proxy from the other.</summary>
    [Fact]
    public async Task TwoOnlineCallsAtOnce_KeepTheirOwnAnswer()
    {
        var asked = 0;
        using var gate = new FolderGate { Holds = 0 };
        var proxy = new WindowsProxy(_ =>
        {
            if (Interlocked.Increment(ref asked) == 2) gate.Ask();
            return Address;
        }, Env(), TimeSpan.FromSeconds(1));
        var defaults = new EngineDefaults { Proxy = proxy };

        var update = await EngineDefaults.SettleAsync(() => defaults, LlmFitCommands.Update(), CancellationToken.None);
        var search = await EngineDefaults.SettleAsync(() => defaults, LlmFitCommands.HfSearch("qwen"), CancellationToken.None);

        Assert.Equal(Address, defaults.ApplyTo(update).Environment["HTTPS_PROXY"]);
        Assert.DoesNotContain("HTTPS_PROXY", defaults.ApplyTo(search).Environment.Keys);
        Assert.DoesNotContain("proxy.example", update.ToString());
    }

    /// <summary>A PAC file on a server that does not answer.</summary>
    [Fact]
    public async Task APacFileThatHangs_HoldsNotTheWindow_AndTheCallGoesOnWithoutAProxy_OrIsCancelled()
    {
        using var gate = new FolderGate { Holds = 0 };
        using var fake = Logging();
        using var host = fake.Host(proxy: new WindowsProxy(_ => { gate.Ask(); return Address; }, Env(), TimeSpan.FromSeconds(1)));
        var start = await Soon.AnswersAsync(() => host.Long.TryStartAsync(LlmFitCommands.Update()));
        Assert.True(start.Started, start.Reason);
        await start.Command!.Completion;
        Assert.DoesNotContain("ENV HTTPS_PROXY=" + Address, fake.LogLines());
        File.Delete(fake.LogFile);

        using var patient = fake.Host(proxy: new WindowsProxy(_ => { gate.Ask(); return Address; }, Env(), Long));
        using var cts = new CancellationTokenSource();
        var waiting = await Soon.ReturnsAsync(() => patient.Long.TryStartAsync(LlmFitCommands.Update(), ct: cts.Token));
        Assert.False(waiting.IsCompleted);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(fake.LogLines());
    }

    [Theory]
    [InlineData("proxy:8080", null, "http://proxy:8080")]
    [InlineData("proxy", "<local>;*.corp.example", "http://proxy:80")]
    [InlineData("http=a:80;https=b:81;ftp=c:82", null, "http://b:81")]
    [InlineData("http://10.1.2.3:3128/", null, "http://10.1.2.3:3128")]
    [InlineData("https=https://b:443", null, "https://b:443")]
    [InlineData("http=a:80", null, null)]
    [InlineData("socks=s:1080", null, null)]
    [InlineData("proxy:8080", "<local>;HUGGINGFACE.co", null)]
    [InlineData("proxy:8080", "https://*face.co", null)]
    [InlineData("proxy:8080", "*", null)]
    [InlineData("proxy:8080", "face.co;http://huggingface.co", "http://proxy:8080")]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    public void TheFixedProxyOfWindows_IsRead(string? servers, string? bypass, string? expected) =>
        Assert.Equal(expected, WindowsProxySettings.Fixed(servers, bypass, HuggingFace));

    /// <summary>Windows itself runs the PAC file, which a small server in the test gives out.</summary>
    [Theory]
    [InlineData("PROXY pac.example:3128; PROXY other.example:1; DIRECT", "http://pac.example:3128")]
    [InlineData("DIRECT", null)]
    public async Task ThePacFile_IsRunByWindows(string answer, string? expected)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var script = $"function FindProxyForURL(url, host) {{ return host == \"huggingface.co\" ? \"{answer}\" : \"PROXY wrong:1\"; }}";
        using var done = new CancellationTokenSource();
        var serving = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await server.AcceptTcpClientAsync(done.Token);
                    await using var stream = client.GetStream();
                    _ = await stream.ReadAsync(new byte[8192], done.Token);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\n" +
                        $"Content-Length: {script.Length}\r\nConnection: close\r\n\r\n{script}"), done.Token);
                }
            }
            catch (OperationCanceledException) { }
        });
        string? proxy = null;
        var read = await Task.Run(() => WindowsProxySettings.TryPac($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/p{Guid.NewGuid():N}.pac", HuggingFace, out proxy));
        await done.CancelAsync();
        await serving;
        Assert.True(read);
        Assert.Equal(expected, proxy);
    }
}
