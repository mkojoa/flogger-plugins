# Alerts and dashboards

Do this once data arrives. The user creates them in Flogger, or gives you an API key that can call
the alert-rules API. Propose the list first; don't create rules nobody asked for.

## Alert kinds

| Kind | Fires when | Query |
|---|---|---|
| `issue_new` | A new issue appears | optional |
| `issue_regression` | A resolved issue comes back | not allowed |
| `issue_frequency` | One issue happens N times in the window | optional |
| `log_count` | Matching logs go above, or below, N in the window | required |
| `span_latency` | p95 of matching spans is above N ms | required |
| `span_error_rate` | The share of matching spans with an error is above N% | required |
| `metric_threshold` | A metric crosses a value | required |
| `users_affected` | An issue reaches N distinct users | optional |

Each rule also has `windowMinutes` (what it looks at), `forMinutes` (how long it must stay true),
`throttleMinutes` (re-notify while it stays firing; `0` means notify once) and `channelIds`.

## Writing the query (FQL)

- Space-separated clauses are **ANDed**. There is no OR: one rule per service, not one rule for "A or B".
- Fields: `service:`, `env:`, `level:`, `kind:`, `status:`, `@attribute`, `-` to negate,
  `duration>500ms`, and quoted text for words in the log message.
- **Always add `env:production`** (or the environment the rule is for). Without it, a test
  environment's traffic hides an outage in production, or sets the alert off for nothing.
- A `log_count` rule that matches a message must use the text the code actually logs. Search for it
  in Logs first and check the count isn't zero, or the rule never fires (or fires all the time for "below").

## A starting set

Per project:

- **New issue** and **Regression**, to the team channel.
- **Error storm**: `issue_frequency` or `log_count` with `level:error`, re-notify every 30 minutes.

Per API or BFF (one rule per service):

- **Failing**: `span_error_rate` above 5% on `service:<name> kind:server env:production`, for 5 minutes.
- **Slow**: `span_latency` p95 above the service's normal plus a margin. Look at a week of data first.

Per worker or pipeline:

- **Stopped**: `log_count` **below** 1 for a message the worker logs on every unit of work, over a
  window longer than its quietest normal gap.
- **Rejecting**: `log_count` above N for its warning message (for example "completed with failures").
- **Failing**: `span_error_rate` on the worker's service, with a higher threshold (10%) and a longer
  window (15 minutes) than an API: one bad file shouldn't page anyone.

Per kind of job the business cares about (exports, payments, imports):

- **Jobs failing**: `log_count` at or above N for the error the job logs when it fails (for example
  `service:<name> level:error "failed for user"`). Alerts can't use product events, so the log line
  is what the rule watches, even when an `export.failed` event is also sent.

Per browser app: **users affected**, `users_affected` at or above 5 on `service:<web service>`.

Re-notify (`throttleMinutes`): 30 on the "failing" and "storm" rules, so a long outage keeps
reminding people; 60 on "jobs failing". For issue kinds it is a per-issue cooldown (default 60).

**Every service gets its own "failing" rule.** When Flogger is added to one more service, add its rule
in the same change, and list in the hand-off which services have one. The project-wide rules (new
issue, regression, error storm) cover it in the meantime, but they don't say *which* service is down.

Example, one system of APIs, workers and portals:

| Rule | Kind | Query | Threshold, window |
|---|---|---|---|
| New issue / Issue came back | `issue_new` / `issue_regression` | none | |
| Error storm | `log_count` | `env:production level:error` | above 500, 15 min |
| Many users hit | `users_affected` | `env:production` | 10 or more, 15 min |
| `<api>` failing (one per API and BFF) | `span_error_rate` | `service:<api> env:production` | above 5%, 5 min |
| `<worker>` failing | `span_error_rate` | `service:<worker> env:production` | above 10%, 15 min |
| Pipeline stopped | `log_count` below | `service:<receiver> "file received" env:production` | below 1, 30 min |
| Rejected / jobs failing | `log_count` | `service:<worker> level:warn "completed with failures" env:production` | above N, 15–30 min |
| Users hit by a page error | `users_affected` | `service:<web> env:production` | 5 or more, 15 min |

## Through the API

- Endpoints: rules are per project, `/api/v1/projects/{projectId}/alert-rules` (and `/alerts` for what
  fired); notification channels are per account, `/api/v1/notification-channels`, **not** under the
  project (that path is a 404).
- Header `X-Flogger-Api-Key: <key>`. Keys have scopes: a key that can manage alerts may still get 403
  on logs, dashboards or events. If a call gets 403, tell the user which scope to add; don't guess.
- `PUT` replaces the whole rule. `GET` it first, change the fields, send all of it back.
- Read a key from a file the user names; never print it, and never commit it. Tell the user to revoke
  any key pasted into a chat.
- Before creating, list the rules and skip names that already exist; `POST` doesn't check for duplicates.
- After changing rules, read them back and show the current value of each: a rule at 0 that should
  have data is the sign of a wrong query. A new rule shows no value until its first evaluation, and a
  service with no production traffic yet (not deployed) stays empty: say so rather than call it broken.
- `GET .../alerts` shows what fired and whether each email was sent. Check it when the user asks
  whether alerts work; it is better proof than the rule list.
- Ask the user to send a test from the channel (Settings → Notifications) to prove the email or Slack
  message arrives.

## Dashboards

Up to 40 widgets. Sources: logs, spans, errors, events, metrics. Charts: line, area, bar, number, top
list, table, heatmap. Templates exist for ASP.NET Core, the .NET runtime and Web Vitals: add those first.

A useful set:

1. **Overview**: requests, error rate and p95 per service; open issues.
2. **One per API**: the ASP.NET Core template filtered to the service, plus slowest endpoints (top list).
3. **Workers**: units processed, failures, duration.
4. **Browser**: the Web Vitals template, JS errors by page.
5. **Business**: from product events ([events.md](events.md)).

Filter each dashboard by `env:` so test traffic doesn't mix in. Share links may need a paid plan.

## Business dashboard from counted events

When an event carries a count for a batch (see [events.md](events.md#batches-count-dont-send-one-per-item)),
chart the **sum of `count`**, not the number of events: one event can stand for thousands of items.

| Widget | Event | Calculation | Split by | Chart |
|---|---|---|---|---|
| Items saved today | `invoices.saved` | sum of `count` | none | number |
| Items saved per day | `invoices.saved` | sum of `count` | `type` | bar, daily |
| Duplicates | `invoices.saved` | sum of `duplicates` | none | line |
| Failed | `invoices.saved` | sum of `failed` | `type` | line |
| Exports | `report.exported` | number of events | `report` | top list |
| Sign-ups | `taxpayer.registered` | number of events | a category property | bar, daily |

Alerts can't be built on product events. To alert on a business failure, also write a log line at
the same place and alert on that with `log_count`.
