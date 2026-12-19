# Product events

Product events are business facts ("signup.completed", "invoice.paid") shown on the project's **Events**
page and usable in dashboards. The browser SDK already sends `page.view` on every page.

## Choosing events

Propose a short list (4 to 8) and let the user choose. Good events:

- mark a business outcome: sign-ups, plan changes, payments, exports, campaigns sent;
- mark a failure the business cares about that isn't an exception (a send that failed permanently,
  a payment declined);
- are **low volume**. Don't track every request or every message sent: traces already cover them, and
  each event counts towards the Flogger plan's quota. Track the batch (`campaign.sent` with counts) or
  the failure, not every success.

Naming: `noun.past_tense_verb`, lowercase, dot-separated: `signup.completed`, `campaign.sent`,
`notification.failed`.

## No personal data

Properties are ids, enums, counts, amounts and booleans only. Never emails, phone numbers, names,
addresses, message content, device tokens, or provider/exception messages (they often quote the
recipient). Write a test that a failure event does not contain the recipient.

## Keep Flogger out of the domain layers (.NET)

Business events happen in Core/Infrastructure/Workers projects that shouldn't reference Flogger. Add a
small interface with a no-op default in the core project, and the Flogger implementation in the host:

```csharp
// Core/Interfaces/IProductEvents.cs
public interface IProductEvents
{
    /// <summary>Keep properties free of personal data: ids, channels and counts only.</summary>
    void Track(string name, IReadOnlyDictionary<string, object?> properties, string? userId = null);
}

public sealed class NoOpProductEvents : IProductEvents
{
    public static readonly NoOpProductEvents Instance = new();
    public void Track(string name, IReadOnlyDictionary<string, object?> properties, string? userId = null) { }
}
```

```csharp
// Api/Observability/FloggerProductEvents.cs
public sealed class FloggerProductEvents(IFlogger flogger) : IProductEvents
{
    public void Track(string name, IReadOnlyDictionary<string, object?> properties, string? userId = null) =>
        flogger.Track(name, properties, userId);
}

// Program.cs
if (floggerEnabled)
    builder.Services.AddSingleton<IProductEvents, FloggerProductEvents>();
else
    builder.Services.AddSingleton<IProductEvents>(NoOpProductEvents.Instance);
```

`IFlogger.Track` never throws, and the event carries the current trace, so it links to the request or
job that produced it. In controllers whose constructor tests already call directly, prefer an action
parameter `[FromServices] IProductEvents events` over a new constructor argument. Where a class is
constructed in tests, pass `NoOpProductEvents.Instance`.

Example:

```csharp
_events.Track("campaign.sent", new Dictionary<string, object?>
{
    ["campaign_id"] = campaign.Id.ToString(),
    ["account_id"] = campaign.AccountId.ToString(),
    ["channel"] = campaign.Channel,
    ["recipients"] = recipients.Count,
});
```

## Without a wrapper (.NET)

When the app already registers Flogger only if a key is set, code that has the service provider can
resolve `IFlogger` directly. It is `null` when Flogger is off, so the call disappears:

```csharp
HttpContext.RequestServices.GetService<IFlogger>()?.Track("report.exported", new Dictionary<string, object?>
{
    ["report"] = report.Key ?? "UNKNOWN",
    ["rows"] = report.RowCount,
});
```

Good for one or two calls in a controller. For handlers in a modular app, register a small
`IBusinessEvents` singleton next to the rest of the monitoring setup (registered always, so handlers
can depend on it; it forwards to `GetService<IFlogger>()?.Track`). Track **after** the work succeeded,
next to the existing log line, not before the save.

## Batches: count, don't send one per item

A worker that saves a file of thousands of items sends **one event per file and type** with counts:

```csharp
var counter = new SaveCounter("invoices.saved");
try
{
    foreach (var item in items)
    {
        if (alreadyInDatabase)      counter.AlreadySaved(type);   // retry or duplicate: not new
        else if (saved)             counter.Saved(type);
        else                        counter.Failed(type);
    }
}
finally
{
    counter.Send(serviceProvider);   // invoices.saved {count, duplicates, failed, type}, then clears
}
```

`SaveCounter` is a few lines: a dictionary from type to three counters, and `Send` calls
`GetService<IFlogger>()?.Track` once per type. Rules learned:

- **Count duplicates separately.** Files are re-sent and workers restart mid-file. If a duplicate key
  error or "saved before the crash" counts as saved, the daily totals are inflated.
- **Send in `finally`**, so a file that fails half-way still reports what it saved and what failed.
- **Enum properties need a fallback.** Map unknown values to `"UNKNOWN"` (`Enum.TryParse` plus
  `Enum.IsDefined`) so a bad value doesn't throw and doesn't create one chart series per raw number.
- Dashboards then chart the **sum of `count`**, not the number of events
  ([alerts-dashboards.md](alerts-dashboards.md#business-dashboard-from-counted-events)).

## Checking events before merging

Test the counter or wrapper with a fake `IFlogger` that records calls: right counts per type, nothing
sent twice, nothing sent when Flogger is off, no personal data in the properties. For DI changes, start
the app once in Development (ASP.NET Core validates the container there) so a handler with a new
dependency fails locally, not on the server. After deploy, the names show on the **Events** page as
soon as the work happens.

## Browser

```ts
import { track } from "@flogger/nextjs";
track("report.exported", { format: "csv", rows: 120 });
```

Volume control without a redeploy: Settings → Sampling, for example keep 10% of `page.view`.
