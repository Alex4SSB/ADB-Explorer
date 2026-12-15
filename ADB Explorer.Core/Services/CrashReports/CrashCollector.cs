using System.Net;
using System.Net.Http;
using System.Text;

namespace ADB_Explorer.Services;

/// <summary>HTTP to the Faro collector: a reachability ping, then a report sent without waiting for its answer.</summary>
public static class CrashCollector
{
    public readonly record struct HttpReachabilityResult(bool IsReachable, int? StatusCode, string? Error);

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            // Grafana Cloud Faro can take 30+ seconds to return 202 Accepted.
            Timeout = TimeSpan.FromSeconds(60),
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd("ADB-Explorer");
        return client;
    }

    /// <summary>
    /// Checks that the Faro collector endpoint responds. Any HTTP status means the server is reachable.
    /// </summary>
    public static async Task<HttpReachabilityResult> PingAsync(Uri url, TimeSpan? timeout = null)
    {
        timeout ??= TimeSpan.FromSeconds(10);

        try
        {
            using var cts = new CancellationTokenSource(timeout.Value);
            using var request = JsonRequest(url, "{}", null);
            using var response = await Client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);

            return new(true, (int)response.StatusCode, null);
        }
        catch (TaskCanceledException)
        {
            return new(false, null, "Request timed out");
        }
        catch (Exception ex)
        {
            return new(false, null, ex.Message);
        }
    }

    /// <summary>Sends JSON in the background without waiting for the caller.</summary>
    public static void PostJsonFireAndForget(Uri url, string json, IReadOnlyDictionary<string, string>? headers = null)
    {
        _ = PostJsonInBackgroundAsync(url, json, headers);
    }

    private static async Task PostJsonInBackgroundAsync(Uri url, string json, IReadOnlyDictionary<string, string>? headers)
    {
        try
        {
            using var request = JsonRequest(url, json, headers);
            using var response = await Client.SendAsync(request).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort after the UI has already confirmed reachability.
        }
    }

    private static HttpRequestMessage JsonRequest(Uri url, string json, IReadOnlyDictionary<string, string>? headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };

        request.Headers.ExpectContinue = false;

        if (headers is not null)
        {
            foreach (var (name, value) in headers)
                request.Headers.TryAddWithoutValidation(name, value);
        }

        return request;
    }
}
