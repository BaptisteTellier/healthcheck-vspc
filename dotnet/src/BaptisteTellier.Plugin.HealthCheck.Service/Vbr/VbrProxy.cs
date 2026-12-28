using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Text.Json;
using Veeam.AC.Service.PluginManager;
using Veeam.VSPC.Plugin.SDK.Registration;
using Veeam.VSPC.Plugin.SDK.Rest;
using Veeam.VSPC.Plugin.SDK.ServiceDiscovery;

namespace BaptisteTellier.Plugin.HealthCheck.Vbr;

public sealed record VbrResponse(HttpStatusCode Status, string Body)
{
    public bool IsSuccess => (int)Status is >= 200 and < 300;
}

/// <summary>Reads the REST API of a managed backup server. It has no way to write: the health check is read-only.</summary>
public interface IVbrProxy
{
    Task<VbrResponse> GetAsync(Guid agentUid, string pathAndQuery, string apiVersion, CancellationToken ct);
}

/// <summary>
/// VSPC forwards {REST address}/proxy/{management agent}/vbr/{path} to the backup server, and the management agent
/// adds the credentials. The plugin signs in with its own VSPC API key, which has the rights of the user who
/// installed the plugin: that has to be a Portal Administrator. No VBR credential ever reaches the plugin.
/// </summary>
public sealed class VbrProxy : IVbrProxy, IDisposable
{
    private readonly IVspcServiceLocator _locator;
    private readonly IVspcApiKeyProvider _key;
    private readonly HttpClient _http;

    public VbrProxy(IVspcServiceLocator locator, IVspcApiKeyProvider key, IPluginCommunicationCertificate vspc)
        : this(locator, key, new HttpClientHandler
        {
            // The key must not follow a redirect to somewhere else.
            AllowAutoRedirect = false,
            // VSPC's certificate may be self-signed. Then it has to be exactly VSPC's own.
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
                errors == SslPolicyErrors.None
                || (vspc.ExpectedServerThumbprint is { Length: > 0 } expected
                    && string.Equals(certificate?.Thumbprint, expected, StringComparison.OrdinalIgnoreCase)),
        })
    {
    }

    internal VbrProxy(IVspcServiceLocator locator, IVspcApiKeyProvider key, HttpMessageHandler handler)
    {
        _locator = locator;
        _key = key;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(100), MaxResponseContentBufferSize = 64 * 1024 * 1024 };
    }

    public void Dispose() => _http.Dispose();

    public async Task<VbrResponse> GetAsync(Guid agentUid, string pathAndQuery, string apiVersion, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var endpoint = await _locator.GetServiceEndpointAsync(VspcServiceName.Rest, ct);
            var root = new Uri($"{endpoint.TrimEnd('/')}/proxy/{agentUid:D}/vbr/");
            var address = new Uri(root, pathAndQuery.TrimStart('/'));

            // With this key, any other address of VSPC would answer as a Portal Administrator.
            if (!address.AbsoluteUri.StartsWith(root.AbsoluteUri, StringComparison.Ordinal))
                throw new InvalidOperationException("The path leaves the backup server.");

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _key.GetAsync(ct));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("x-api-version", apiVersion);

            using var response = await _http.SendAsync(request, ct);

            // A 401 that comes back is about the plugin's own key: the management agent renews the VBR token itself.
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                _key.Invalidate();
                continue;
            }

            return new VbrResponse(response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        }
    }

    /// <summary>The reason in an error body of VBR or VSPC, bounded, or the status code when there is none.</summary>
    public static string Reason(VbrResponse response)
    {
        try
        {
            using var body = JsonDocument.Parse(response.Body);
            var root = body.RootElement;
            var text = root.Str("message")
                ?? (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errors", out var errors)
                    && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0
                        ? errors[0].Str("message")
                        : null);
            if (!string.IsNullOrWhiteSpace(text))
                return $"HTTP {(int)response.Status}: {(text.Length > 300 ? text[..300] + "…" : text)}";
        }
        catch (JsonException)
        {
            // Not JSON: the status code is all there is to say.
        }

        return $"HTTP {(int)response.Status}";
    }
}
