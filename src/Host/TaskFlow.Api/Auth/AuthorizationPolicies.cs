using EF.FlowEngine.AdminApi;
using Microsoft.AspNetCore.Authorization;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Api.Auth;

/// <summary>Configures authorization policies host behavior for TaskFlow runtime services.</summary>
public static class AuthorizationPolicies
{
    public const string TenantMatch = "TenantMatch";
    public const string TenantAdmin = "TenantAdmin";
    public const string GlobalAdmin = "GlobalAdmin";
    public const string StatusTransition = "StatusTransition";

    /// <summary>Registers task flow authorization dependencies in the service container.</summary>
    public static IServiceCollection AddTaskFlowAuthorization(this IServiceCollection services)
    {
        var authenticatedUserPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(authenticatedUserPolicy)
            .SetDefaultPolicy(authenticatedUserPolicy)
            .AddPolicy(GlobalAdmin, policy =>
                policy.RequireRole(AppConstants.ROLE_GLOBAL_ADMIN))
            .AddPolicy(FlowEngineAdminApiExtensions.AdminPolicy, policy =>
                policy.RequireRole(AppConstants.ROLE_GLOBAL_ADMIN))
            .AddPolicy(FlowEngineAdminApiExtensions.PlatformPolicy, policy =>
                policy.RequireRole(AppConstants.ROLE_GLOBAL_ADMIN))
            .AddPolicy(FlowEngineAdminApiExtensions.HumanTaskPolicy, policy =>
                policy.RequireAssertion(context =>
                    context.User.IsInRole(AppConstants.ROLE_GLOBAL_ADMIN)
                    || context.User.IsInRole(AppConstants.ROLE_TENANT_ADMIN)
                    || context.User.IsInRole("TenantMember")))
            .AddPolicy(TenantMatch, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireAssertion(context =>
                      {
                          // GlobalAdmin bypasses tenant check
                          if (context.User.IsInRole(AppConstants.ROLE_GLOBAL_ADMIN))
                              return true;

                          // TenantMember or TenantAdmin required, plus tenant_id claim must be present
                          var hasTenantRole = context.User.IsInRole("TenantMember")
                                          || context.User.IsInRole(AppConstants.ROLE_TENANT_ADMIN);
                          var hasTenantClaim = context.User.HasClaim(c => c.Type == "tenant_id");
                          return hasTenantRole && hasTenantClaim;
                      }))
            .AddPolicy(TenantAdmin, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireAssertion(context =>
                          context.User.IsInRole(AppConstants.ROLE_GLOBAL_ADMIN)
                          || context.User.IsInRole(AppConstants.ROLE_TENANT_ADMIN)))
            .AddPolicy(StatusTransition, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireAssertion(context =>
                          context.User.IsInRole(AppConstants.ROLE_GLOBAL_ADMIN)
                          || context.User.IsInRole(AppConstants.ROLE_TENANT_ADMIN)
                          || context.User.IsInRole("TenantMember")));

        return services;
    }
}
