using Microsoft.Net.Http.Headers;
using System.Net.Http.Json;

namespace Test.Support.Hosting;

/// <summary>Supplies the antiforgery cookie and header for Admin API tests.</summary>
public static class FlowEngineAdminTestAuthentication
{
    /// <summary>Requests tokens from the host for a test client with automatic cookies disabled.</summary>
    public static async Task AddAntiforgeryAsync(HttpClient client, CancellationToken ct)
    {
        using var response = await client.GetAsync("/api/flowengine/admin/antiforgery", ct);
        response.EnsureSuccessStatusCode();
        var tokens = await response.Content.ReadFromJsonAsync<RequestTokens>(ct)
            ?? throw new InvalidOperationException("The Admin API did not return antiforgery tokens.");
        var cookie = SetCookieHeaderValue.Parse(response.Headers.GetValues(HeaderNames.SetCookie).Single());
        client.DefaultRequestHeaders.Add(HeaderNames.Cookie, $"{cookie.Name}={cookie.Value}");
        client.DefaultRequestHeaders.Add(tokens.HeaderName, tokens.RequestToken);
    }

    private sealed record RequestTokens(string HeaderName, string RequestToken);
}