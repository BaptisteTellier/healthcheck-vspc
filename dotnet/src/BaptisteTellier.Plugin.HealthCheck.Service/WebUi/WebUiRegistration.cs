using BaptisteTellier.Plugin.HealthCheck.WebUi.Api;

namespace BaptisteTellier.Plugin.HealthCheck.WebUi;

/// <summary>Registers the classes behind the generated controllers, and marks their assembly.</summary>
public static class WebUiRegistration
{
    public static IServiceCollection AddHealthCheckWebUi(this IServiceCollection services)
    {
        services.AddScoped<HealthChecksControllerImpl>();
        services.AddScoped<SettingsControllerImpl>();
        services.AddScoped<AboutControllerImpl>();
        return services;
    }
}
