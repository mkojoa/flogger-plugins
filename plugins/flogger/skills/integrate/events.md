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

## Browser

```ts
import { track } from "@flogger/nextjs";
track("report.exported", { format: "csv", rows: 120 });
```

Volume control without a redeploy: Settings → Sampling, for example keep 10% of `page.view`.
