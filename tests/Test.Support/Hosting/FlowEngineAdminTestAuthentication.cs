using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Test.Support.Hosting;

/// <summary>Supplies the real antiforgery cookie and header for in-process Admin API tests.</summary>
public static class FlowEngineAdminTestAuthentication
{
    /// <summary>Creates antiforgery tokens for the identity authenticated by the test host.</summary>
    public static async Task AddAntiforgeryAsync(HttpClient client, IServiceProvider hostServices)
    {
        using var scope = hostServices.CreateScope();
        var services = scope.ServiceProvider;
        var context = new DefaultHttpContext { RequestServices = services };
        var authentication = await context.AuthenticateAsync();
        context.User = authentication.Principal ?? throw new InvalidOperationException("The test host must authenticate the Admin API test client.");

        var tokens = services.GetRequiredService<IAntiforgery>().GetTokens(context);
        var cookieName = services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.Cookie.Name;
        client.DefaultRequestHeaders.Add("Cookie", $"{cookieName}={tokens.CookieToken}");
        client.DefaultRequestHeaders.Add(tokens.HeaderName!, tokens.RequestToken);
    }
}