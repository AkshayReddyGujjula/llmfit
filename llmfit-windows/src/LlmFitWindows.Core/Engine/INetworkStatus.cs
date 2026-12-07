using System.Net.NetworkInformation;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// Whether Windows reports a network connection. This is an app state, not an llmfit value: llmfit's hf-search
/// prints the same "No GGUF models found" line offline as for a search with no hits, and download and update
/// fail with their own messages. Pages may show this before hf-search, download and update.
/// </summary>
public interface INetworkStatus
{
    bool IsAvailable { get; }
}

/// <summary>Windows' own answer (<see cref="NetworkInterface.GetIsNetworkAvailable"/>).</summary>
public sealed class WindowsNetworkStatus : INetworkStatus
{
    public bool IsAvailable
    {
        get
        {
            try { return NetworkInterface.GetIsNetworkAvailable(); }
            catch (NetworkInformationException) { return true; } // Unknown: do not block the user.
        }
    }
}
