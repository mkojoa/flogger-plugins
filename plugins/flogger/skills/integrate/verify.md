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
6. **Events.** `page.view` from the browser; business events once they happen.
7. **Nothing rejected.** No 401/403 from ingest in the browser console or the server logs.
8. **Still works without Flogger.** With the key unset, or the endpoint unreachable, the app starts and
   serves normally (check this locally before merging).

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
| No data at all, no errors | Wrong project's key, or the time range doesn't include now | Check the key's project; set the range to the last 15 minutes |

## Server-side checks (when the user hosts Flogger and gives access)

Only with the user's go-ahead. On the Flogger host, ClickHouse tables `spans`, `logs`, `error_events` and
`product_events` all have `service` and `timestamp` columns; count rows per service for the last 30
minutes to see exactly what arrived.
