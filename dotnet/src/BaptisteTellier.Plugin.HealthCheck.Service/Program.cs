using BaptisteTellier.Plugin.HealthCheck.Alarms;
using BaptisteTellier.Plugin.HealthCheck.Notifications;
using BaptisteTellier.Plugin.HealthCheck.Runs;
using BaptisteTellier.Plugin.HealthCheck.Settings;
using BaptisteTellier.Plugin.HealthCheck.Status;
using BaptisteTellier.Plugin.HealthCheck.Vbr;
using BaptisteTellier.Plugin.HealthCheck.Vspc;
using BaptisteTellier.Plugin.HealthCheck.WebUi;
using Microsoft.AspNetCore.Authorization;
using Veeam.VSPC.Plugin.SDK.Alarms;
using Veeam.VSPC.Plugin.SDK.Auth;
using Veeam.VSPC.Plugin.SDK.Configuration;
using Veeam.VSPC.Plugin.SDK.Data;
using Veeam.VSPC.Plugin.SDK.Hosting;
using Veeam.VSPC.Plugin.SDK.Scheduling;
using Veeam.VSPC.Plugin.SDK.Scoping;
using Veeam.VSPC.Plugin.SDK.Settings;
using Veeam.VSPC.Plugin.SDK.Status;
using Veeam.VSPC.Plugin.SDK.WebUi;

const string portalAdministratorOnly = "PortalAdministratorOnly";

var builder = WebApplication.CreateBuilder(args);

// The host: port, registration with VSPC, mutual TLS, logs and the typed clients of the VSPC services.
builder.AddVspcPlugin();

builder.Services.AddPluginSettings<HealthCheckSettings>();
builder.Services.AddPluginSettingsConfigurationPart<HealthCheckSettings>();

// The runs and their reports: a SQLite file in the data directory of the plugin.
builder.Services.AddVspcPluginSqliteDb<HealthDbContext>(options => options.DatabaseFileName = "healthchecks.db");
builder.Services.AddSingleton<HealthRunStore>();

// Backup servers: the list comes from VSPC, and the data from the servers themselves through VSPC's REST API proxying.
builder.Services.AddSingleton<IBackupServerDirectory, BackupServerDirectory>();
builder.Services.AddSingleton<IVbrProxy, VbrProxy>();
builder.Services.AddSingleton<VbrCollector>();

builder.Services.AddSingleton<HealthCheckRunner>();
builder.Services.AddSingleton<HealthCheckQueue>();
builder.Services.AddHostedService<HealthCheckWorker>();

// Not the schedule of the health checks, which the administrator sets in the plugin: how often the job looks at it.
builder.Services.AddPluginJob<ScheduledHealthCheckJob>("*/5 * * * *");

builder.Services.AddSingleton<IPluginAlarmTemplateSource, HealthAlarms>();
builder.Services.AddSingleton<HealthAlarmPublisher>();
builder.Services.AddSingleton<HealthEmail>();
builder.Services.AddSingleton<IPluginStatusSource, HealthStatusSource>();

builder.Services.AddHealthCheckWebUi();
builder.Services.AddVspcPluginRestConventions(typeof(WebUiRegistration).Assembly);

// VSPC does not check the role of the user, and the proxy reads a backup server with the rights of its management
// agent. So this policy is what keeps every other role away from the servers of all companies.
builder.Services.AddAuthorization(options => options.AddPolicy(
    portalAdministratorOnly,
    new AuthorizationPolicyBuilder(VspcUserAuthenticationOptions.DefaultScheme)
        .RequireAuthenticatedUser()
        .AddRequirements(new PluginOwnerScopeRequirement())
        .RequireRole(nameof(VspcUserRole.Administrator))
        .Build()));

var app = builder.Build();

// VSPC calls the service endpoints and fetches the package files itself. Only a call that it forwards for a browser
// carries X-Forwarded-For. The REST specification does not expose these paths; this is the second lock on that door.
app.Use(async (context, next) =>
{
    if (context.Request.Headers.ContainsKey("X-Forwarded-For")
        && (context.Request.Path.StartsWithSegments("/api/v1/service") || context.Request.Path.StartsWithSegments("/content")))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    await next(context);
});

app.UseVspcPluginRestConventions();
app.UseVspcPlugin();
app.MapControllers().RequireAuthorization(portalAdministratorOnly);

app.RunVspcPlugin(args);
