# .NET: ASP.NET Core, workers, Serilog, Hangfire, SQL Server

Packages (NuGet), all supporting .NET 5 and later:

| Package | When |
|---|---|
| `Flogger.Sdk.AspNetCore` | Web apps and APIs (pulls in `Flogger.Sdk`) |
| `Flogger.Sdk` | Worker services and console apps |
| `Flogger.Sdk.Serilog` | Apps that log through Serilog |

Use the latest published version (`dotnet add package Flogger.Sdk.AspNetCore`). After adding, run
`dotnet list package --vulnerable --include-transitive` and tell the user about anything flagged,
saying whether it came from Flogger or was already there.

## ASP.NET Core

Register only when the key is set, so nothing changes without it. Read every value from configuration;
`AddFlogger` doesn't bind a section on its own and throws if `IngestionKey` or `ServiceName` is empty.

```csharp
using Flogger.Sdk;
using Flogger.Sdk.AspNetCore;

// Logs, traces and errors go to Flogger when Flogger:IngestionKey is set; without it, nothing is sent.
var floggerKey = builder.Configuration["Flogger:IngestionKey"];
var floggerEnabled = !string.IsNullOrWhiteSpace(floggerKey);
if (floggerEnabled)
{
    builder.Services
        .AddFlogger(o =>
        {
            o.IngestionKey = floggerKey!;
            o.ServiceName = builder.Configuration["Flogger:ServiceName"] ?? "myapp-api";
            o.Environment = builder.Configuration["Flogger:Environment"] ?? builder.Environment.EnvironmentName.ToLowerInvariant();
            o.Release = builder.Configuration["Flogger:Release"];
            if (builder.Configuration["Flogger:Endpoint"] is { Length: > 0 } endpoint)
                o.Endpoint = endpoint;
            if (builder.Configuration.GetValue<double?>("Flogger:TracesSampleRate") is { } rate)
                o.TracesSampleRate = rate;
        })
        .AddAspNetCore();
}

// ...

var app = builder.Build();
app.UseForwardedHeaders();          // if the app has it: keep it first
app.UseExceptionHandler("/error");  // if the app has it
if (floggerEnabled)
    app.UseFlogger();               // after UseExceptionHandler, before routing and auth
```

What this gives: a trace per request (health paths ignored), `HttpClient` calls as child spans,
`ILogger` logs linked to the trace, unhandled request exceptions as issues with the user from the `sub`
or `NameIdentifier` claim, runtime and HTTP metrics, and process-level crashes. Incoming `traceparent`
headers are honoured, so browser calls join the same trace.

Map config from env in the deployment (double underscore = section separator):

```yaml
# docker-compose (api service)
environment:
  Flogger__IngestionKey: ${FLOGGER_INGESTION_KEY:-}
  Flogger__Endpoint: ${FLOGGER_ENDPOINT:-https://flogger.persol-enterprise.com}
  Flogger__TracesSampleRate: ${FLOGGER_TRACES_SAMPLE_RATE:-1.0}
  Flogger__Release: ${API_IMAGE_TAG:-}   # whatever variable holds the deployed version
```

Add the same variables, empty, to the repo's `.env.example` with a one-line comment each.

### Settings from Vault or another flat key store

Configuration keys are case-insensitive, so a lower-case section works the same:
`"flogger__environment"`, `"flogger__ingestionKey"`, `"flogger__serviceName"`, `"flogger__tracesSampleRate"`.
Give the user one block per environment, ready to paste. Keep the environment names identical across
every service of the system (for example `development`, `staging`, `production`): Flogger filters by them.

For a release with no extra setting, publish with the short commit (7 characters, easy to read on the
Releases page) as the version and read it back. On a Windows runner with PowerShell, use
`$($env:GITHUB_SHA.Substring(0,7))` instead:

```sh
dotnet publish -c Release -p:InformationalVersion=${GITHUB_SHA::7} -p:IncludeSourceRevisionInInformationalVersion=false
```

```csharp
o.Release = Assembly.GetEntryAssembly()?
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0];
```

### .NET 5, 6 and 7

The SDK brings `Microsoft.Extensions.*` 10.x. Warnings such as "not tested with net6.0" are expected and
harmless. Don't downgrade the SDK to silence them.

## Apps with their own error middleware

`UseFlogger()` reports **every** exception that passes through it, including business exceptions the
app's own middleware later turns into 400, 404 or 409. That fills Flogger with issues that aren't bugs.
If the app maps exceptions to status codes itself, leave out `UseFlogger()` and report from that
middleware, only for 5xx:

```csharp
catch (Exception ex)
{
    var (status, body) = Map(ex);                       // the app's existing mapping
    if (status < 500)
        logger.LogWarning("{Method} {Path} was rejected ({Status}): {Reason}",
            context.Request.Method, context.Request.Path.Value, status, ex.Message);
    else
        ReportServerError(context, logger, ex);
    await WriteResponse(context, status, body);
}

static void ReportServerError(HttpContext context, ILogger logger, Exception ex)
{
    var flogger = context.RequestServices.GetService<IFlogger>();   // null when Flogger is off
    var id = flogger?.CaptureException(ex, s => s
        .SetRequest(new FloggerRequest { Method = context.Request.Method,
            Url = $"{context.Request.Scheme}://{context.Request.Host}{context.Request.Path}" }) // no query string
        .SetUser(context.User.FindFirst("sub")?.Value));
    if (id is { } eventId && eventId != Guid.Empty && !context.Response.HasStarted)
        context.Response.Headers["X-Flogger-Event-Id"] = eventId.ToString();   // support can find the issue
    logger.LogError(ex, "{Method} {Path} failed", context.Request.Method, context.Request.Path.Value);
}
```

A client that disconnects (`OperationCanceledException` with `RequestAborted` cancelled) is not an
error: log it at Debug.

## Keep it quiet

Most noise comes from the framework, not the app. Start here:

| Source | Level |
|---|---|
| `Microsoft`, `System` | Warning |
| `Microsoft.Hosting.Lifetime` | Information (start and stop) |
| `System.Net.Http.HttpClient` (incl. `OtlpTraceExporter`) | Warning, otherwise every export logs itself and loops |
| `Duende`, `IdentityServer` | Warning |
| App's "Handling X" / "Handled X" / "Request started" logs | Debug |

Drop logs that only repeat an error already reported with more context, for example `Error` logs from
`Microsoft.EntityFrameworkCore` and `Microsoft.AspNetCore.Authentication.JwtBearer` when the error
middleware reports the same exception with the request and user.

Ignore paths that aren't worth a trace: API docs (`/swagger`, `/docs`), SignalR hubs (connections stay
open for hours), static files and health checks: `AddAspNetCore(o => o.IgnoredPaths.Add("/swagger"))`.

With Serilog, also drop `Microsoft.AspNetCore.Hosting.Diagnostics` below Warning before the Flogger sink:
those logs contain the raw query string.

## SQL Server calls

Show each request's database calls under its trace (query text, without parameter values):

```sh
dotnet add package OpenTelemetry.Instrumentation.SqlClient
```

```csharp
using System.Diagnostics;
using OpenTelemetry.Trace;

// Only calls made inside a trace: a poller hitting the database every few seconds would otherwise
// create a trace per poll.
builder.Services.ConfigureOpenTelemetryTracerProvider(t =>
    t.AddSqlClientInstrumentation(o => o.Filter = _ => IsInsideTrace()));

static bool IsInsideTrace()
{
    var current = Activity.Current;   // the filter may run before or after the SQL span starts
    var parent = current?.Source.Name == "OpenTelemetry.Instrumentation.SqlClient" ? current.Parent : current;
    return parent is not null;
}
```

Pick the version of `OpenTelemetry.Instrumentation.SqlClient` that matches the OpenTelemetry version the
Flogger SDK brings (`dotnet list package --include-transitive`). Register it inside the key check.

## Worker services and console apps

`Flogger.Sdk` works with `Host.CreateApplicationBuilder` the same way, without `AddAspNetCore()` and
`UseFlogger()`. Background loops get no automatic spans: wrap each unit of work.

```csharp
public sealed class SyncWorker(IFlogger flogger, ILogger<SyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using (var span = flogger.StartSpan("sync.run"))
            {
                try { await RunOnceAsync(ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    span?.SetStatus(ActivityStatusCode.Error, ex.Message);
                    flogger.CaptureException(ex);
                    logger.LogError(ex, "Sync failed");
                }
            }
            await Task.Delay(TimeSpan.FromMinutes(1), ct);
        }
    }
}
```

Start the span around **real work** (one file, one batch, one message), not around every poll: a loop
that wakes every few seconds and finds nothing should send nothing. Put the item's id (file name,
batch id) on the span as a tag, and log one summary line per batch instead of one line per record.

When `IFlogger` may not be registered (no key), inject `IServiceProvider` and use
`GetService<IFlogger>()`, or register your own no-op wrapper. Don't make the worker require Flogger.

## Serilog

Keep `AddFlogger` (traces, `IFlogger`) and add the sink. `ILogger` calls go through Serilog, so nothing
is sent twice. Logged exceptions at `Error` and above also become issues.

```csharp
using Flogger.Sdk.Serilog;

builder.Services.AddSerilog((services, logger) =>
{
    logger.ReadFrom.Configuration(builder.Configuration).WriteTo.Console();
    if (floggerEnabled)
        logger.WriteTo.Flogger(services);   // throws if AddFlogger wasn't called
});
```

## Hangfire

Hangfire catches job exceptions and retries, so the SDK never sees them. Copy
[templates/FloggerJobFilter.cs](templates/FloggerJobFilter.cs) into the API project (for example
`Observability/FloggerJobFilter.cs`, fix the namespace) and register it only when Flogger is on:

```csharp
using OpenTelemetry.Trace;

if (floggerEnabled)
    builder.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddSource(FloggerJobFilter.SourceName));

builder.Services.AddHangfire((services, config) =>
{
    config /* existing storage and serializer setup, unchanged */;
    if (floggerEnabled)
        config.UseFilter(new FloggerJobFilter(services.GetRequiredService<IFlogger>()));
});
```

The filter:

- stores the caller's `traceparent` as a job parameter when the job is created, so the job's span
  becomes a child of the request that queued it;
- wraps each run in a span named `JOB <Type>.<Method>` with `job.id` and `job.attempt`;
- reports an exception to Flogger only on the **last** attempt, following the job's own
  `[AutomaticRetry]` (most specific wins, as in Hangfire), so retried failures don't create issues;
- ignores `OperationCanceledException` (shutdown).

Survey note: jobs that **log and return** on a permanent failure (instead of throwing) never reach the
filter as errors. Their `LogError` shows as an error log on the job's trace. If the user wants those
counted, track a `<thing>.failed` product event at that point (see [events.md](events.md)).

Add a unit test for `IsLastAttempt` against a real job type with `[AutomaticRetry(Attempts = N)]`:
attempts below N return false, N returns true, and a job with `Attempts = 0` returns true at once.

## Handled errors, users, custom spans

```csharp
var id = flogger.CaptureException(ex, s => s.SetTag("gateway", "momo").SetFingerprint("momo", ex.Code));
flogger.SetUser(userId);                         // AsyncLocal: set it in the flow that captures
using var span = flogger.StartSpan("payment.charge", [new("order.id", order.Id)]);
```

Own `ActivitySource`s are exported only if named after `ServiceName` or added with
`ConfigureOpenTelemetryTracerProvider(t => t.AddSource("Name"))`. Own meters: `o.Meters.Add("Name")`.

## Options worth knowing

`TracesSampleRate` (default 1.0; errors are always sent), `CaptureLogs`, `CaptureMetrics`,
`RemoteConfig` (sampling rules from Flogger, on by default), `ShutdownTimeout` (5 s flush on stop).
`AddAspNetCore(o => o.IgnoredPaths.Add("/ping"))` to skip more paths.

## Removing an old sink (Seq and others)

When Flogger replaces Seq or another sink, remove the package, its options class and its settings, and
tell the user which settings to delete from each environment (for example `Seq__ServerUrl`). Then check
two things that bite later:

- **Leftover DLLs.** Deploys that copy over the folder keep `Serilog.Sinks.Seq.dll` and
  `Serilog.Sinks.PeriodicBatching.dll`. If startup loads every DLL in the folder
  (`Directory.GetFiles(..., "*.dll")` then `AppDomain.Load`), it crashes with `FileNotFoundException`.
  Wrap the load and skip what can't be loaded:

  ```csharp
  try { assemblies.Add(AppDomain.CurrentDomain.Load(AssemblyName.GetAssemblyName(file))); }
  catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
  {
      Console.WriteLine($"Skipping {Path.GetFileName(file)}: not part of this build.");
  }
  ```

  Also tell the user to delete those DLLs on each server that already has the new build.
- **Alert emails.** If the app emailed someone on errors, Flogger alerts replace that. Ask before removing it.
