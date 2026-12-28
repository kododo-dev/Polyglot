using Kododo.CultureWay;
using Kododo.CultureWay.PostgreSQL;
using Kododo.CultureWay.UI;
using Kododo.Polyglot.Web;
using Kododo.Polyglot.Web.Api;
using Kododo.Polyglot.Web.Auth;
using Kododo.Polyglot.Web.Data;
using Kododo.Polyglot.Web.Demo;
using Kododo.Polyglot.Web.History;
using Kododo.Polyglot.Web.Ways;
using Kododo.Way.Shell;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

var polyglot = builder.Configuration.GetSection(PolyglotOptions.SectionName).Get<PolyglotOptions>()
               ?? new PolyglotOptions();
var auth = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>()
           ?? new AuthOptions();
var api = builder.Configuration.GetSection(ApiOptions.SectionName).Get<ApiOptions>()
          ?? new ApiOptions();
var demo = builder.Configuration.GetSection(DemoOptions.SectionName).Get<DemoOptions>()
           ?? new DemoOptions();
var connectionString = builder.Configuration.GetConnectionString("Default");
var cultures = polyglot.GetCultures();
var editorPath = polyglot.GetEditorPath();

demo.Apply(auth);
auth.Validate(connectionString);
api.Validate();
demo.Validate(auth);

// The API needs keys, which need the admin UI to issue and revoke them.
var apiEnabled = api.Enabled && auth.Enabled;

builder.Services.AddSingleton(polyglot);
builder.Services.AddSingleton(auth);
builder.Services.AddSingleton(api);
builder.Services.AddSingleton(demo);
var healthChecks = builder.Services.AddHealthChecks();
if (!string.IsNullOrWhiteSpace(connectionString))
    healthChecks.AddCheck("database", new DatabaseHealthCheck(connectionString), tags: ["ready"]);

builder.Services.AddWayShell(shell => EditorIntegration.ConfigureShell(shell, auth.Enabled, demo));
builder.Services.AddCultureWay(x =>
{
    x.Options.SupportedCultures = cultures;
    x.Options.DefaultCulture = polyglot.DefaultCulture.Trim().Length > 0 ? polyglot.DefaultCulture.Trim() : cultures[0];
    x.AddEditor(editor => EditorIntegration.ConfigureEditor(editor, auth.Enabled, demo.Enabled));
    if (!string.IsNullOrWhiteSpace(connectionString))
        x.UsePostgreSQL(connectionString);
});

if (auth.Enabled)
{
    builder.Services.AddPolyglotAuth(connectionString!, auth);
    // The history needs the database, and a user to attribute changes to.
    builder.Services.AddPolyglotHistory();
}

if (apiEnabled)
    builder.Services.AddPolyglotApi(api);

var forwardedHeaders = new ForwardedHeadersOptions();
var behindProxy = ReverseProxy.TryConfigure(forwardedHeaders, polyglot.TrustedProxies);

var app = builder.Build();

// Before the forwarded headers are applied, as they are then gone from the request.
var forwardedWarning = new UntrustedForwardedHeadersWarning(forwardedHeaders, behindProxy, app.Logger);
app.Use((context, next) =>
{
    forwardedWarning.Check(context);
    return next(context);
});

// First, so the sign-in and API rate limits count the client's address, never one a client made up.
if (behindProxy)
    app.UseForwardedHeaders(forwardedHeaders);

if (!string.IsNullOrWhiteSpace(polyglot.PathBase))
{
    app.UsePathBase("/" + polyglot.PathBase.Trim('/'));
    // Routing has to come after the path base is removed; otherwise it is added first and matches the full path.
    app.UseRouting();
}

if (string.IsNullOrWhiteSpace(connectionString))
    app.Logger.LogWarning(
        "No ConnectionStrings:Default configured. Translations are kept in memory and will be lost on restart.");

if (auth.Enabled)
    await app.InitializeAuthAsync(auth);
else
    app.Logger.LogWarning(
        "Authentication is disabled (Polyglot:Auth:Enabled=false). Anyone who can reach this instance can edit translations.");

await app.InitializeCultureWayAsync();

if (demo.Enabled)
    await app.SeedDemoAsync(demo, apiEnabled);

if (api.Enabled && !auth.Enabled)
    app.Logger.LogWarning(
        "The delivery API is not mapped: it needs authentication (Polyglot:Auth:Enabled=true), " +
        "without which there is no way to issue or revoke an API key.");

if (auth.Enabled)
{
    // Ahead of authentication, so that requests carrying an invalid key are limited too.
    app.UseRateLimiter();
    app.UseAuthentication();
    app.UseAuthorization();
}

// Liveness: the process is up. Readiness: it can also reach the database.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");

if (auth.Enabled)
{
    // The sign-in page and its stylesheet, script and icon; open to everyone.
    app.MapStaticAssets();
    app.MapRazorPages().WithStaticAssets();
}

if (apiEnabled)
{
    app.MapPolyglotApi();
    if (api.OpenApi.Enabled)
    {
        app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
        app.MapOpenApi("/openapi/{documentName}.yaml").AllowAnonymous();
        app.MapPolyglotApiReference(demo);
    }
}

// Every page is a Way in the shell's panel at the root, which lists those the user may open, in this order.
var panel = app.UseWayShell("/");
if (auth.Enabled)
    app.MapOverviewWay();
var editor = app.UseCultureWay(editorPath);
// The published preview editor calls DeleteAsync and RemoveSupportedCultureAsync separately.
// Enlist both writes until CultureWay ships the single transactional store operation.
if (!string.IsNullOrWhiteSpace(connectionString) &&
    typeof(Kododo.CultureWay.Core.Store.IStore).GetMethod(nameof(TranslationHistoryStore.DeleteCultureAsync)) is null)
    editor.AddEndpointFilter(LegacyCultureDeletion.InTransactionAsync);
if (auth.Enabled)
{
    panel.RequireAuthorization();
    editor.RequireAuthorization(PolyglotPolicies.Editor);
    app.MapAdminWays();
}
else
{
    // Without sign-in anyone may edit, as the warning above says; outside Development the editor otherwise answers 403.
    panel.AllowAnonymous();
    editor.AllowAnonymous();
}

app.Run();

public partial class Program;
