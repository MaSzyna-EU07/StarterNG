using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using StarterNG.Application;
using StarterNG.Application.Abstractions;

namespace StarterNG.Infrastructure;

/// <summary>
/// Fetches the published GPU policy and its signature (the same address with .sig), once a day at most, in the
/// background; the store decides whether to take it. Nothing is fetched while no address is set or no key is trusted.
/// </summary>
public static class GpuPolicyFetch
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public static async Task<GpuPolicyAcceptance?> RunAsync(GpuPolicyStore store, HttpClient http, Uri address, IDiagnosticsLog log,
                                                           CancellationToken token)
    {
        if (!store.HasKeys || !store.Due())
            return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Timeout);
        try
        {
            byte[] policy = await http.GetByteArrayAsync(address, timeout.Token).ConfigureAwait(false);
            string signature = await http.GetStringAsync(new Uri(address + ".sig"), timeout.Token).ConfigureAwait(false);
            store.MarkChecked();
            var result = store.Accept(policy, signature);
            if (result is not GpuPolicyAcceptance.Stored and not GpuPolicyAcceptance.NotNewer)
                log.Log($"GPU policy from {address} not taken: {result}");
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !token.IsCancellationRequested))
        {
            // tried again at a later start
            log.Log($"fetching the GPU policy from {address}", ex);
            return null;
        }
    }
}
