using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>HTTP calls to a service with a key. Every failure becomes a <see cref="ReadableException"/> without the key in it.</summary>
internal static class ApiClient
{
    public static HttpClient Create(IHttpClientFactory factory, string service, string? address, string keyHeader, string? key)
    {
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(key))
        {
            throw new ReadableException($"{service} isn't set up yet.", 503);
        }

        if (!Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ReadableException($"The {service} address must start with http:// or https://.");
        }

        // Checked here so that an error about the header can't put the key in the log.
        key = key.Trim();
        if (key.Any(c => c is <= ' ' or > '~'))
        {
            throw new ReadableException($"The {service} API key has a space or a character that can't be part of a key.");
        }

        var client = factory.CreateClient(SameHostRedirects.ClientName);
        client.BaseAddress = baseUri;
        client.Timeout = TimeSpan.FromSeconds(20);
        client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
        client.DefaultRequestHeaders.Add(keyHeader, key);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, string service, HttpRequestMessage message, CancellationToken ct)
    {
        try
        {
            return await client.SendAsync(message, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw new ReadableException($"{service} can't be reached right now.");
        }
        catch (InvalidOperationException ex)
        {
            throw new ReadableException(ex.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ReadableException($"{service} took too long to answer.");
        }
    }

    public static async Task<JsonNode?> ReadAsync(HttpResponseMessage response, string service, CancellationToken ct)
    {
        try
        {
            return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (JsonException)
        {
            throw new ReadableException($"{service} gave an answer that isn't from its API. Check the address.");
        }
    }
}
