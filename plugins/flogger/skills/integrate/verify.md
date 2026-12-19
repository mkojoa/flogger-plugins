# Verify it works

A green build proves little. After the user has created the key, set it, and deployed, check each item
and report what you saw, with evidence (status codes, trace ids, counts).

## Checklist

1. **Every service reports.** In Flogger, the project's Services page (or Traces filtered by service) shows
   each name: `<app>-api`, `<app>-ui`, `<app>-ui-browser`, workers. A missing name points at that
   process's key or config.
2. **The browser sends.** Load the live site in a real browser (Playwright if available). The page should
   make requests to the Flogger endpoint: `GET /ingest/v1/config` 200, `POST /v1/traces` 200,
   `POST /ingest/v1/events` 202. `curl` doesn't run the page's JavaScript, so it can't check this.
   To confirm the key was baked in, fetch the page's `/_next/static/chunks/*.js` and search for `flg_ing_`.
3. **Distributed trace.** Trigger one browser action that calls the API (a harmless failed sign-in with an
   `@example.test` address works). Capture the request's `traceparent`
   (`00-<trace id>-<span id>-01`) and find that trace id in Flogger: it should hold the browser span
   and the API span as its child.
4. **Background job under its request.** Trigger something that queues a job (for example a test send).
   Its trace should show the request, then `JOB <Type>.<Method>`, then the outgoing provider call.
5. **Release.** The CI log shows `Flogger release <version>: HTTP 201` (or 200), and the Releases page
   lists it. The version matches the `release` on spans.
6. **Events.** `page.view` from the browser; business events once they happen, with the expected properties.
7. **Nothing rejected.** No 401/403 from ingest in the browser console or the server logs.
8. **Still works without Flogger.** With the key unset, or the endpoint unreachable, the app starts and
   serves normally (check this locally before merging).

## Before merging (locally)

Run the app with a fake endpoint (a small HTTP server that accepts `POST /v1/traces`, `/v1/logs`,
`/ingest/v1/*` and prints what arrives), with `Flogger:Endpoint` pointing at it. Then check:

- a 4xx request creates **no** issue, only a warning log;
- a real 5xx creates **one** issue with the request and user, and no secrets or query strings;
- background loops that find nothing send nothing;
- with no key, nothing is sent and the app works as before.

## Problems seen in practice

| Symptom | Cause | Fix |
|---|---|---|
| Browser sends nothing, server data arrives | `NEXT_PUBLIC_FLOGGER_KEY` wasn't set when the image was **built** | Set the CI variable, rebuild the UI image |
| Browser requests get 403 | The key has **Allowed origins** that don't include the site | Add the exact origin (scheme + host) in Settings → Ingestion |
| Browser requests blocked, no response | Site's Content Security Policy, or an ad blocker | Add the Flogger endpoint to `connect-src` |
| Browser and API in separate traces | API on another origin without `tracePropagationTargets`, or its CORS blocks `traceparent` | Add the target and allow the header |
| API starts failing after enabling | Key set but `ServiceName` empty, or another invalid option (`AddFlogger` throws at startup) | Fix the option; keep registration inside the key check |
| Release step says "not set; skipping" | Secret saved as an environment or Dependabot secret, or on another repo | Add it as a repository secret |
| Still skipping after adding the secret | A GitHub re-run reused the old run | Start a fresh workflow run |
| Hangfire failures not showing as issues | The job logs and returns instead of throwing, or retries aren't used up yet | Expected; see the job's error log, or add a `*.failed` event |
| Duplicate logs | Serilog sink plus `ILogger` provider both sending | With Serilog as the provider, `WriteTo.Flogger` alone sends logs |
| App crashes at startup after the release: `Could not load file or assembly 'Serilog.Sinks.PeriodicBatching'` (or another removed package) | Deploy copied over the folder and left the old DLL; startup code loads every DLL in the folder | Delete the leftover DLLs on each server and recycle the app; make the loader skip DLLs it can't load ([dotnet.md](dotnet.md#removing-an-old-sink-seq-and-others)) |
| Flogger full of issues for 400/404/409 | `UseFlogger()` reports every exception, including business exceptions the app maps to 4xx | Report from the app's error middleware, 5xx only ([dotnet.md](dotnet.md#apps-with-their-own-error-middleware)) |
| One error shows as two or three issues | The JWT or EF Core handler logs the error, then the middleware reports it again | Drop those framework `Error` logs; keep the middleware report |
| Thousands of traces from a worker or poller | A span or SQL span per poll | Spans around real work only; SQL spans only inside a trace |
| Browser and BFF in separate traces, odd calls to a beacon host | Another APM script (New Relic) overwrites `traceparent` | Remove the other APM script and its CSP domains |
| `/flogger-config.js` shows `null` | No browser key in the server's settings, or the app wasn't restarted | Add the setting, redeploy or recycle |
| Build warnings "not tested with net6.0" | The SDK brings Microsoft.Extensions 10 on older .NET | Expected; harmless |
| CI build fails: `@flogger/browser/dist/index.js Module parse failed: Unexpected token` (passes locally) | Create React App 4 / webpack 4 can't parse `?.`; newer browser data in CI means Babel no longer converts it | Compile the package with the app's Babel rule ([react.md](react.md#react-17-or-older-or-a-key-set-at-runtime-bff)) |
| New deploy run stays `pending` with no jobs | An older run of the same workflow is still waiting for approval | Cancel the older run (with the user's agreement); the new one starts |
| A `log_count` alert never fires, or always fires | The query has no `env:`, or the quoted text isn't what the code logs | Search the query in Logs first; add `env:production` ([alerts-dashboards.md](alerts-dashboards.md)) |
| An outage, but the alert email only says "error storm" | The service has no rule of its own | Add a `span_error_rate` rule per service ([alerts-dashboards.md](alerts-dashboards.md#a-starting-set)) |
| Creating a dashboard gets 403 | API keys can't manage dashboards | Use a signed-in user's token, or build them in the UI ([dashboards.md](dashboards.md#access)) |
| "Slowest endpoints" shows only `GET` and `POST` | Older ASP.NET Core names request spans by method | Group by `@url.path` ([dashboards.md](dashboards.md#1-find-out-what-the-data-really-looks-like)) |
| A dashboard widget is empty | Nothing happened yet (no failures, service not in production, new event), or a wrong query | Run the query on `/timeseries`: 200 with no data is fine, 400 is a broken widget |
| Business totals on a dashboard are far too low | The widget counts events, but each event carries a batch `count` | Chart the sum of `count` |
| No data at all, no errors | Wrong project's key, or the time range doesn't include now | Check the key's project; set the range to the last 15 minutes |

## Server-side checks (when the user hosts Flogger and gives access)

Only with the user's go-ahead. On the Flogger host, ClickHouse tables `spans`, `logs`, `error_events` and
`product_events` all have `service` and `timestamp` columns; count rows per service for the last 30
minutes to see exactly what arrived.
