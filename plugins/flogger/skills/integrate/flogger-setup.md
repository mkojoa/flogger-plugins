# Flogger setup (done by the user in the dashboard)

Claude can't sign in to Flogger. Give the user these steps, adapted to their app, and wait for them to
report back. Flogger: https://flogger.persol-enterprise.com

## 1. Create a project

One project per app or system (the API, its workers and its UI share one project).

1. Open the project switcher at the top of the sidebar and choose **New project**.
2. Name it after the app. You land on **Settings → Ingestion**.

## 2. Create an ingestion key

Ingestion keys (`flg_ing_…`) can only **send** data to one project. They are safe in browser bundles
and mobile apps.

1. **Settings → Ingestion**, create a key.
2. If the app has a browser part, add its site under **Allowed origins** (exact scheme and host, for
   example `https://app.example.com`). Leave it empty to accept any site. A key with allowed origins
   rejects other sites with 403.
3. Copy the key immediately: it is shown only once.

Use **one key for every service of the app**, browser included. Services are told apart by their
service name. When several apps share one project and key (one system, many repos), leave **Allowed
origins** empty: browsers always send their origin, so every site not listed would be rejected.

## 3. Create an API key (only for release reporting from CI)

API keys (`flg_api_…`) can read and manage data. They belong in CI secrets only, never in an app.

1. **Settings → API keys** (owners and admins only; shared by every project in the account).
2. Create a key, optionally limited to the CI runner's IP addresses. Copy it.
3. Also copy the **project id**: the GUID in the address bar after `/dashboard/` when the project is open.

## 4. Where each value goes

| Value | Where | Used by |
|---|---|---|
| Ingestion key | Server/runtime env (for example `FLOGGER_INGESTION_KEY` in the server's `.env`, or a pipeline secret mapped to the container) | .NET API and workers, Next.js server |
| Ingestion key (same value) | CI **variable** (GitHub Actions *Variables*, Azure DevOps variable), passed as a Docker build arg | Next.js browser bundle (`NEXT_PUBLIC_*` is baked in at build time) |
| API key | CI **secret** (`FLOGGER_API_KEY`) | Release step |
| Project id | CI **variable** (`FLOGGER_PROJECT_ID`) | Release step |

Why the same ingestion key is stored twice: the browser code is compiled during the image build, which
runs in CI, not on the server, so CI needs its own copy. When the key is rotated, update both and redeploy.

In GitHub, repository secrets are under Settings → Secrets and variables → Actions → **Secrets →
Repository secrets**. Environment secrets and Dependabot secrets are separate and are not visible to a
normal workflow job, a common mistake.

## 5. Optional, after data arrives

- **Alerts and dashboards**: add a channel under Settings → Notifications (email, Slack, Teams), then
  follow [alerts-dashboards.md](alerts-dashboards.md) for the rules and [dashboards.md](dashboards.md)
  for the dashboards to create.
- **Sampling**: Settings → Sampling can drop or thin traces, logs, events or errors without a redeploy
  (for example drop `GET /health`, keep 10% of `page.view`). Dropped data doesn't count towards usage.
- **Privacy**: Settings → Privacy for scrubbing rules.
