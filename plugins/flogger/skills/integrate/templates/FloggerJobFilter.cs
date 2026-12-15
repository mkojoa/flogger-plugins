using System.Diagnostics;
using Flogger.Sdk;
using Hangfire;
using Hangfire.Client;
using Hangfire.Common;
using Hangfire.Server;

namespace MyApp.Api.Observability; // change to the project's namespace

/// <summary>
/// Traces each Hangfire job under the request that queued it, and reports a job's last failed
/// attempt to Flogger. Earlier attempts that Hangfire will retry are not reported.
/// </summary>
public sealed class FloggerJobFilter(IFlogger flogger) : JobFilterAttribute, IClientFilter, IServerFilter
{
    public const string SourceName = "MyApp.Jobs"; // any name; register it with AddSource

    private const string TraceParentParameter = "traceparent";
    private const string ActivityItem = "flogger.activity";
    private static readonly ActivitySource Source = new(SourceName);

    public void OnCreating(CreatingContext context)
    {
        if (Activity.Current is { } current)
            context.SetJobParameter(TraceParentParameter, current.Id);
    }

    public void OnCreated(CreatedContext context) { }

    public void OnPerforming(PerformingContext context)
    {
        var job = context.BackgroundJob.Job;
        ActivityContext.TryParse(context.GetJobParameter<string?>(TraceParentParameter), null, out var parent);

        var activity = Source.StartActivity($"JOB {job.Type.Name}.{job.Method.Name}", ActivityKind.Consumer, parent);
        activity?.SetTag("job.id", context.BackgroundJob.Id);
        activity?.SetTag("job.attempt", RetryCount(context) + 1);
        context.Items[ActivityItem] = activity;
    }

    public void OnPerformed(PerformedContext context)
    {
        var activity = context.Items.TryGetValue(ActivityItem, out var item) ? item as Activity : null;
        try
        {
            if (context.Exception is null || context.ExceptionHandled)
                return;

            // Hangfire wraps the job's own exception.
            var ex = context.Exception is JobPerformanceException { InnerException: { } inner } ? inner : context.Exception;
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

            if (ex is OperationCanceledException || !IsLastAttempt(context))
                return;

            var job = context.BackgroundJob.Job;
            flogger.CaptureException(ex, s => s
                .SetTag("job.id", context.BackgroundJob.Id)
                .SetTag("job.type", job.Type.Name)
                .SetTag("job.method", job.Method.Name)
                .SetTag("job.attempt", (RetryCount(context) + 1).ToString()));
        }
        finally
        {
            activity?.Dispose();
        }
    }

    private static int RetryCount(PerformContext context) => context.GetJobParameter<int?>("RetryCount") ?? 0;

    // The most specific [AutomaticRetry] wins, as in Hangfire itself.
    private static bool IsLastAttempt(PerformContext context) => IsLastAttempt(context.BackgroundJob.Job, RetryCount(context));

    public static bool IsLastAttempt(Job job, int retryCount)
    {
        var retry = JobFilterProviders.Providers.GetFilters(job)
            .Select(f => f.Instance)
            .OfType<AutomaticRetryAttribute>()
            .LastOrDefault();
        return retryCount >= (retry?.Attempts ?? 0);
    }
}
