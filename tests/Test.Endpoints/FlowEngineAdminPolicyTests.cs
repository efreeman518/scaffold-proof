using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Contracts;

namespace Test.Endpoints;

/// <summary>
/// D-075: whoever may save a workflow definition decides which API calls and document reads it makes for every tenant
/// a trigger later runs it for, and the admin start route starts instances with no tenant. Workflow authoring (the
/// <c>FlowEngine.Admin</c> and <c>FlowEngine.Platform</c> policies on <c>MapFlowEngineAdmin</c>)
/// therefore stays GlobalAdmin-only, a role that already
/// reads every tenant; the attachment-backed store bounds each evidence read to the instance's tenant on top. The policy
/// is checked as the API host composes it: TaskFlow's role policies and the package's scope-claim defaults share the names.
/// Endpoint tier: the real host's authorization services, synthetic principals, no requests.
/// </summary>
[TestClass]
public sealed class FlowEngineAdminPolicyTests
{
    private const string Why =
        "D-075: workflow authoring acts for every tenant, so it must require GlobalAdmin and nothing narrower.";

    [TestMethod]
    [TestCategory("Endpoint")]
    [DataRow("FlowEngine.Admin")]
    [DataRow("FlowEngine.Platform")]
    public async Task WorkflowAuthoringPolicy_RequiresGlobalAdmin_AndNothingNarrower(string policy)
    {
        using var factory = new CustomApiFactory(EndpointStyles.Service);
        var authorization = factory.Services.GetRequiredService<IAuthorizationService>();

        Assert.IsTrue((await authorization.AuthorizeAsync(Principal(AppConstants.ROLE_GLOBAL_ADMIN), policy)).Succeeded, Why);
        foreach (var role in new[] { AppConstants.ROLE_TENANT_ADMIN, AppConstants.ROLE_TENANT_MEMBER, AppConstants.ROLE_SYSTEM })
        {
            Assert.IsFalse((await authorization.AuthorizeAsync(Principal(role), policy)).Succeeded, $"{role}: {Why}");
        }

        var scopeOnly = Principal(AppConstants.ROLE_TENANT_ADMIN, new Claim("scope", policy));
        Assert.IsFalse((await authorization.AuthorizeAsync(scopeOnly, policy)).Succeeded,
            $"a {policy} scope claim without the GlobalAdmin role: {Why}");

        var scaffold = new ClaimsPrincipal(new ClaimsIdentity(ScaffoldPrincipal.Claims.Select(c => new Claim(c.Type, c.Value)), ScaffoldPrincipal.SchemeName));
        Assert.IsTrue((await authorization.AuthorizeAsync(scaffold, policy)).Succeeded, $"The shipped identity must satisfy {policy}.");
    }

    private static ClaimsPrincipal Principal(string role, params Claim[] extra) =>
        new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "policy-test"), new Claim("tenant_id", ScaffoldPrincipal.TenantId), new Claim(ClaimTypes.Role, role), .. extra],
            authenticationType: "policy-test"));
}
