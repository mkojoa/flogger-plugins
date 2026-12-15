# .NET: ASP.NET Core, workers, Serilog, Hangfire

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
