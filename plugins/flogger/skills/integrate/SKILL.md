---
name: integrate
description: Connect an app to Flogger (logs, traces, errors, background jobs, releases and product events). Covers ASP.NET Core and .NET worker services, Hangfire, Serilog, React (Vite, Create React App, React Router), React with a C# API or the ASP.NET Core + React template, Next.js (server and browser), GitHub Actions and Azure DevOps. Surveys the app, proposes a plan, instruments it so it stays off until a key is set, and verifies data arrives.
when_to_use: Use when the user asks to add, integrate, set up or connect Flogger, observability, monitoring, error tracking, logging or tracing in a .NET, C#, React or Next.js app; to send Hangfire job failures, deploys or business events to Flogger; or to check why an app's data is not showing in Flogger.
---

# Connect an app to Flogger

Flogger collects an app's errors, logs, traces, metrics and product events in one place. Its SDKs are
`Flogger.Sdk.AspNetCore` / `Flogger.Sdk` / `Flogger.Sdk.Serilog` on NuGet, and `@flogger/react` and
`@flogger/nextjs` on npm.
The hosted endpoint is `https://flogger.persol-enterprise.com`.

Work in four phases. Do not skip the plan: show it and wait for the user's go-ahead before editing.

## Phase 1: Survey

Read the code before proposing anything. Find out:

- **Stack and versions.** .NET target framework (the SDK supports .NET 5 and later), ASP.NET Core or a
  worker (`Host.CreateApplicationBuilder`), Next.js version (15 or 16) or plain React (Vite or Create React
  App, React Router version), pnpm/npm/yarn. Note an ASP.NET Core + React template (`*.Server` with a
  `*.client` or `ClientApp/` folder built during `dotnet publish`).
- **Logging.** Plain `ILogger`, or Serilog (`UseSerilog`, `AddSerilog`, `Log.Logger`).
- **Background work.** Hangfire (`AddHangfire`, `BackgroundJob.Enqueue`, `[AutomaticRetry]`), hosted services,
  Quartz, MassTransit. Note how each job reports failure: does it throw, or log and return?
- **Outgoing calls.** `HttpClient` to providers or other services: these become spans automatically.
- **How the browser reaches the API.** Same origin (for example `/api` through nginx, or a React app served
  by ASP.NET Core) or another domain (then the API's CORS must allow `traceparent`).
- **Config and secrets.** Where env vars come from (`.env` on a server, compose `environment:`, Key Vault,
  pipeline variables). Never put keys in tracked `appsettings.json`.
- **Build and deploy.** Dockerfiles (build args for `NEXT_PUBLIC_*`), GitHub Actions or Azure DevOps, how the
  image tag or version is set, and whether deploys run on a self-hosted agent.
- **Repo rules.** Branch and pull-request conventions, commit style, existing tests.

## Phase 2: Plan

Show the user a short plan, then ask before changing files. The plan covers:

1. **Flogger setup the user does in the dashboard** (Claude can't): see [flogger-setup.md](flogger-setup.md).
   One project per app, one ingestion key for all of its services.
2. **Service names**, one per process: `<app>-api`, `<app>-worker`, `<app>-ui` (Next.js server),
   `<app>-ui-browser` (Next.js browser) or `<app>-web` (React). Same key, different names; Flogger separates them by name.
3. **What each part sends** (a table: part → logs / traces / errors / events).
4. **Background jobs**: which job framework, and that only a job's last failed attempt becomes an issue.
5. **Releases** from CI, and **business events** to add (see [events.md](events.md)).
6. **Where the key goes**: server env for the backend and Next.js server; a build variable for the browser.
7. **Decisions for the user**: sampling (default keep all traces), which events, which pull requests.

Default to doing the backend first in its own pull request, then the UI, then releases and events.

## Phase 3: Instrument

Follow the stack guides. Each has exact code:

- .NET (ASP.NET Core, workers, Serilog, Hangfire): [dotnet.md](dotnet.md), with
  [templates/FloggerJobFilter.cs](templates/FloggerJobFilter.cs) for Hangfire.
- Next.js (server, browser, error pages, Docker build args): [nextjs.md](nextjs.md).
- React (Vite, Create React App, React Router), React with a C# API, and the ASP.NET Core + React
  template: [react.md](react.md).
- Releases from CI: [ci-releases.md](ci-releases.md) (GitHub Actions and Azure DevOps).
- Product events: [events.md](events.md).

Rules that apply everywhere:

- **Off until there is a key.** Register Flogger only when the key is set. With no key the app behaves
  exactly as before, so the change can be merged and deployed before anyone creates a key.
- **Never break the app.** The SDKs send in the background and drop data instead of blocking. Don't add
  code that awaits Flogger on a request path, and don't let a CI step for Flogger fail a deploy.
- **No personal data in events or tags**: ids, channels, counts and statuses only. No emails, phone
  numbers, names, message bodies or provider error text (it often contains the recipient).
- **Release = the deployed version** (image tag or short commit sha), the same value in the SDK options
  and the CI release step, so issues link to the deploy that caused them.
- Keep comments few and short. Match the repo's style, nullable settings and test framework.
- Add tests where logic is yours (for example the Hangfire filter's last-attempt check, or that a
  failure event carries no recipient). Run the existing build, lint and tests before committing.
- Work on a branch and open a pull request unless the user says otherwise.

## Phase 4: Verify

Don't report success from a green build alone. Follow [verify.md](verify.md): confirm each service name
arrives, that a browser click and its API call share one trace, that a job span sits under the request
that queued it, that events and the release appear, and that nothing is rejected. It also lists the
problems seen in practice and their fixes.

## Hand-off

Finish with: what was changed (by pull request), what the user must still do (create keys, set
variables and secrets, redeploy), and how to check it in Flogger. Suggest two alerts to start with:
**New issue** to email, and **Span error rate** on the main API service.
