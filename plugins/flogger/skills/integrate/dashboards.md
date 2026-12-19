# Dashboards

Build them once data arrives: look at what the services really send, propose the set, then create them
through the API with every widget tested first. This is how the eVAT system (7 APIs and workers, 2
portals) got 16 dashboards and 196 widgets in one go, with none broken.

## Access

API keys **cannot** create dashboards (they get 403): only Releases, and alerts with
`canManageAlerts`. Dashboards need a signed-in user. Either:

- the user creates them in the UI from your list, or
- the user signs in and gives you their session token (browser DevTools → Network → any `/api/v1/…`
  request → `Authorization: Bearer …`). Save it to a file, read it from there, never print or commit
  it, delete the file when done, and tell the user to **sign out** afterwards, which ends the token
  (otherwise it lasts about 12 hours). If they pasted it into the chat, say so plainly.

Calls: `Authorization: Bearer <token>`, base `https://flogger.persol-enterprise.com/api/v1/projects/{projectId}`.

## 1. Find out what the data really looks like

Don't write widgets from what the code should send. Ask Flogger (all `POST /timeseries` with
`"from"` 7 days back and `"total": true`, one value per group):

| Question | Request |
|---|---|
| Which services send requests | `{source: spans, aggregation: count, query: "kind:server", groupBy: service}` |
| Which environments | `{source: spans, aggregation: count, groupBy: environment}` |
| Which services log, and how much | `{source: logs, aggregation: count, groupBy: service}` |
| Which product events and properties | `GET /events/names`, then `GET /events/properties?name=<event>` |
| Which metrics | `GET /metrics` |
| What a request is called | `{source: spans, query: "kind:server service:<api>", groupBy: name}` |
| The route attribute | try `groupBy: "@url.path"` and `"@http.route"` |
| How SQL calls are marked | `{source: spans, query: "kind:client", groupBy: "@db.namespace"}`, and `groupBy: name` |
| Hosts called | `{source: spans, query: "kind:client", groupBy: "@server.address"}` |
| Worker traces | `{source: spans, query: "kind:internal", groupBy: name}` |
| Which templates fit | `GET /dashboards/templates` (`detected: true` = the metrics exist) |
| What already exists | `GET /dashboards` |

What eVAT's answers changed:

- Request spans on older ASP.NET Core are named only `GET` / `POST`. **Group endpoints by
  `@url.path`** (`@http.route` was mostly empty).
- `@url.path` includes static files (`/app-assets/…`, `/css/…`). Leave them out with
  `-@url.path:/app-assets* -@url.path:/assets* -@url.path:/lib* -@url.path:/css* -@url.path:/js*`.
- SQL calls had no `db.system`/`db.statement`; they are `kind:client` spans named after the statement
  (`EXECUTE spCreateInvoiceSync`, `SELECT [Clients]`) with `@db.namespace` = the database.
- Workers sent `kind:internal` spans (`process invoice file`): use them for processing time and failures.
- The identity server already sent sign-in events (`idp.user_login_success`, `…_failure` with
  `reason`, `idp.token_issued_success`): a sign-in dashboard came for free.
- Web Vitals wasn't detected (no browser data yet), so that template was left for later.

## 2. Widget rules

A widget is `{ id, title, visualization, query, layout }`; `query` is a `TimeseriesQuery`:
`{ source, aggregation, query?, groupBy?, field?, metric? }`.

| `source` | aggregations | `groupBy` |
|---|---|---|
| `spans` | `count`, `error_rate` (%), `avg`, `p50`, `p95`, `p99`, `max` (ms) | `service`, `name`, `kind`, `status`, `environment`, `release`, `@attr` |
| `logs` | `count` | `service`, `level`, `environment`, `release`, `@attr` |
| `errors` | `count`, `unique_users` | `service`, `type`, `environment`, `release`, `@tag` |
| `events` | `count`, `unique_users`, `sum`/`avg`/`min`/`max` of `field` | `name`, `service`, `@property` |
| `metrics` (`metric` required) | `avg`, `min`, `max`, `sum`, `rate`, `count`, `p50`–`p99` | `service`, `@attr` |

- **Put the environment in every widget's query** (`env:production`): a board has no filter of its own.
- **No OR in FQL**: two services means two widgets (Taxpayer requests, Admin requests), not one.
- `*` works only at the end of a value (`/assets*`); `@attr:*` is rejected.
- Quote values with spaces: `name:"process invoice file"`, `"Invoice file received"`.
- `groupBy` shows the top 10 groups.
- `number`, `top_list` and `table` show one value for the board's range; `top_list`/`table` need `groupBy`.
- `heatmap` takes spans or a histogram metric, with `aggregation: count`.
- Counted events (one per batch): **sum of `count`**, never the number of events
  ([events.md](events.md#batches-count-dont-send-one-per-item)).
- Layout is a 12-column grid: number tiles `w 3, h 3`, charts `w 6, h 6`, lists `w 6, h 7`,
  heatmaps `w 12, h 6`; fill left to right, start a new row when `x + w > 12`.
- Up to 40 widgets a board, 100 boards a project.
- Not chartable: the list of releases and the count of open issues. They stay on the Releases and
  Issues pages.
- Never chart personal data (emails, IPs, TINs, names) even if an event carries it. eVAT's
  `idp.user_login_failure` carried `remote_ip`: it was left off and reported to the user.

## 3. Test every widget, then create

1. For each widget, `POST /timeseries` (or `/heatmap`) with its query, `from` 7 days back and
   `total: true`. A `400 invalid_query` is a broken widget: fix it before saving.
2. Note the widgets with **no data**, and say why for each: nothing failed (error charts at zero),
   the service isn't in production yet, or the event is new. They stay; they fill in by themselves.
3. Skip names that already exist (`POST /dashboards` doesn't check), then `POST /dashboards` with
   `{ name, description, widgets }`. Prefix names with the system (`eVAT - Overview`) so they sort together.
4. Add the detected templates: `POST /dashboards/templates/aspnetcore` (and `web-vitals`, `dotnet-runtime`
   when detected).
5. `GET /dashboards` and report each board with its widget count.

## 4. The set

Replace `<api>`, `<worker>` and the event names with the system's own. `P` = `env:production`, in
every query.

**Overview**: is everything up?

| Widget | Query | Chart |
|---|---|---|
| Requests, Error rate %, Errors captured | spans `count` / `error_rate` on `kind:server`; errors `count` | number |
| Main business count (e.g. invoices saved) | events `sum` of `count` | number |
| Requests, error rate %, p95 per service | spans on `kind:server`, `groupBy: service` | line |
| Errors per service | errors `count`, `groupBy: service` | bar |
| Top errors | errors `count`, `groupBy: type` | top list |
| Users affected by errors | errors `unique_users`, `groupBy: service` | top list |
| Error logs per service | logs `count`, `-level:info -level:debug -level:warn`, `groupBy: service` | line |

**One per API** (`s` = `service:<api> kind:server`), 16 widgets:

| Widget | Query | Chart |
|---|---|---|
| Requests, Error rate %, p95 (ms), Errors captured | spans `count`/`error_rate`/`p95` on `s`; errors on `service:<api>` | number |
| Requests, Error rate %, p95 | same | line |
| Status codes | spans `count` on `s`, `groupBy: "@http.response.status_code"` | bar |
| Busiest / slowest endpoints | spans `count` / `p95` on `s` + static-file exclusions, `groupBy: "@url.path"` | top list |
| Endpoints with errors | spans `count` on `s status:error`, `groupBy: "@url.path"` | table |
| Top errors | errors `count` on `service:<api>`, `groupBy: type` | top list |
| Error and warning logs | logs on `service:<api> -level:info -level:debug`, `groupBy: level` | line |
| Database time p95 | spans `p95` on `service:<api> kind:client`, `groupBy: "@db.namespace"` | line |
| Slowest database calls | spans `p95` on `service:<api> kind:client`, `groupBy: name` | top list |
| Response time distribution | spans `count` on `s` | heatmap |

**Pipeline** (files or messages in, work done, failures): received (a log message `count`), processed
(events `sum` of `count`, by type), duplicates and failed (events `sum` of `duplicates` / `failed`),
"completed with failures" logs, worker time per unit and failure % (`kind:internal` span `p95` /
`error_rate`), worker errors (errors by `type`), worker warnings (logs by `level`).

**Portals / BFFs**: per portal: requests, error rate, p95, busiest and slowest pages (`@url.path`);
browser page errors (`errors` on the web service), users hit (`unique_users`), page views
(`events count name:page.view`). Add the Web Vitals template once it is detected.

**Sign-in and security** (when the identity server sends events): sign-ins, failed sign-ins, users
signed in (`unique_users`), tokens issued; failures by `@reason`; sign-ins by `@client_id`; sign-outs;
401 and 403 per service (`@http.response.status_code:401`, `groupBy: service`); users turned away for
being disabled (a log message).

**Database**: calls, p95, error rate, slowest and most frequent (`kind:client`, `groupBy: name`), p95
and calls per database (`@db.namespace`), calls per service, failed calls (`status:error`), heatmap.

**Releases**: errors, error rate %, p95, requests and error logs, each `groupBy: release`.

**Business**: the product events, see [Business dashboard](#business-dashboard-from-counted-events).

**Jobs** (exports, imports): completed, failed, cancelled (events `count`), items (`sum` of `rows`),
time (`avg` of `duration_s` by type), largest (`max` of size), job trace `p95`.

**Dependencies**: outgoing calls, p95 and failures per host (`kind:client`, `groupBy: "@server.address"`);
metrics `http.client.request.duration` (p95), `http.client.open_connections`, `dns.lookup.duration`.

**Capacity**: metrics `http.server.active_requests` (avg), `http.server.request.duration` (p95, and
`count` for throughput), `http.client.active_requests`, and a heatmap of `http.server.request.duration`.

**Flogger usage**: logs, spans, events and errors in total; logs and spans per service; events per
name; logs per level; busiest span names. Shows what to sample or quieten before it costs quota.

CPU, memory and GC charts (the `dotnet-runtime` template) need runtime metrics, which the .NET SDK
sends only on .NET 9 and later.

## Business dashboard from counted events

When an event carries a count for a batch, chart the **sum of `count`**, not the number of events:
one event can stand for thousands of items. eVAT's:

| Widget | Event | Calculation | Split by | Chart |
|---|---|---|---|---|
| Invoices saved | `invoices.saved` | sum of `count` | none | number |
| Invoices saved per type | `invoices.saved` | sum of `count` | `@type` | bar |
| Duplicates | `invoices.saved` | sum of `duplicates` | none | line |
| Failed per type | `invoices.saved` | sum of `failed` | `@type` | line |
| VSDC reports saved | `vsdc_reports.saved` | sum of `count` | none | bar |
| Registered by company type | `taxpayer.registered` | count | `@company_type` | bar |
| Cloud versus on-premise | `taxpayer.registered` | count | `@deployment` | bar |
| By tax office | `taxpayer.registered` | count | `@tax_office` | top list |
| Onboarding stages | `taxpayer.stage_changed` | count | `@stage` | top list |
| Reports downloaded | `report.exported` | count | `@report` | top list |
| Exports by report | `export.completed` | count | `@report` | top list |

Alerts can't be built on product events. To alert on a business failure, also write a log line at
the same place and alert on that with `log_count` ([alerts-dashboards.md](alerts-dashboards.md)).

## Hand-off

List each dashboard with its widget count and what it answers; which widgets are empty and why; what
was left out (release list, open issues, templates not detected); any personal data found in events.
Remind the user to sign out if they lent a session token. Staging copies: same boards with
`env:staging-qa`, only if asked.
