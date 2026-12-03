using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using StarterNG.Application;

namespace StarterNG.Infrastructure;

/// <summary>
/// Sends crash reports by eu07.ingest/1: PUT {server}/v1/reports/{crash id} with the package as application/zip.
/// The same id sent again is taken as already there, so a sending cut off half way is simply repeated.
/// </summary>
public sealed class IngestTransport : ICrashTransport
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly HttpClient _http;
    private readonly Uri _server;

    public IngestTransport(HttpClient http, Uri server)
    {
        _http = http;
        _server = server;
    }

    /// <summary>The server's address, when it is one: https, or http to this computer (a server under test).</summary>
    public static Uri? ServerOf(string? address)
    {
        if (string.IsNullOrWhiteSpace(address) || !Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri))
            return null;
        bool local = uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp;
        return uri.Scheme == Uri.UriSchemeHttps || local ? uri : null;
    }

    public async Task<CrashSendResult> SendAsync(CrashPackage package, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Timeout);
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(_server, $"v1/reports/{Uri.EscapeDataString(package.CrashId)}"));
        request.Content = new ByteArrayContent(package.Zip);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        try
        {
            using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return Judge(response.StatusCode, body);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new CrashSendResult(CrashSendOutcome.RetryLater, "timed out");
        }
        catch (HttpRequestException ex)
        {
            return new CrashSendResult(CrashSendOutcome.RetryLater, ex.Message);
        }
    }

    /// <summary>What an answer of the server means for the report.</summary>
    public static CrashSendResult Judge(HttpStatusCode status, string body)
    {
        int code = (int)status;
        if (code is >= 200 and < 300)
            return new CrashSendResult(CrashSendOutcome.Accepted, Field(body, "short_id"));
        if (status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || code >= 500)
            return new CrashSendResult(CrashSendOutcome.RetryLater, $"{code} {Field(body, "error")}".TrimEnd());
        return new CrashSendResult(CrashSendOutcome.Refused, $"{code} {Field(body, "error")}".TrimEnd());
    }

    private static string? Field(string body, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
