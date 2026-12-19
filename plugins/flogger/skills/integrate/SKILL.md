---
name: integrate
description: Connect an app to Flogger (logs, traces, errors, background jobs, releases and product events). Covers ASP.NET Core and .NET worker services, Hangfire, Serilog, SQL Server, React (Vite, Create React App, React Router, React 17), React with a C# API or a BFF, Next.js (server and browser), GitHub Actions and Azure DevOps. Surveys the app, proposes a plan, instruments it so it stays off until a key is set, and verifies data arrives.
when_to_use: Use when the user asks to add, integrate, set up or connect Flogger, observability, monitoring, error tracking, logging or tracing in a .NET, C#, React or Next.js app; to replace Seq, New Relic or another logging or APM tool with Flogger; to send Hangfire job failures, deploys or business events to Flogger; to set up Flogger alerts or build Flogger dashboards; or to check why an app's data is not showing in Flogger, or why an app broke after Flogger was added.
---

# Connect an app to Flogger

Flogger collects an app's errors, logs, traces, metrics and product events in one place.
Endpoint: `https://flogger.persol-enterprise.com`. Docs: `https://flogger.persol-enterprise.com/docs`.

| Package | For |
|---|---|
| `Flogger.Sdk.AspNetCore` (NuGet) | ASP.NET Core APIs, sites and BFFs |
| `Flogger.Sdk` (NuGet) | Worker services and console apps |
| `Flogger.Sdk.Serilog` (NuGet) | Apps that log through Serilog |
| `@flogger/react` (npm) | React 18 or later |
| `@flogger/browser` (npm) | Any browser app, including React 17 and older |
| `@flogger/nextjs` (npm) | Next.js 15 and 16 |

Work in four steps: **survey, plan, instrument, verify**. Show the plan and wait for the user's
go-ahead before editing anything.

## 1. Survey

Read the code first. Note:

- **Stack**: .NET version (the SDK needs .NET 5+), web app or worker, React version, Next.js version,
  package manager.
- **Logging**: plain `ILogger` or Serilog, and any other sink or APM tool already there (Seq, New Relic,
  Application Insights). Two tracers on one page fight over `traceparent`: plan to remove the old one.
- **Error handling**: does the app have its own exception middleware that turns business exceptions
  into 4xx responses? Then follow [dotnet.md](dotnet.md#apps-with-their-own-error-middleware).
- **Background work**: Hangfire, hosted services, pollers, queues. How does a job fail: throw, or log and return?
- **Database**: SQL Server through EF Core or ADO.NET is worth tracing ([dotnet.md](dotnet.md#sql-server-calls)).
- **Browser to API**: same origin (a BFF or an `/api` proxy) or another domain (CORS must allow `traceparent`).
- **Config and secrets**: appsettings, environment variables, Vault, Key Vault, pipeline variables.
  Keys never go in tracked files.
- **Build and deploy**: CI system, how the version is set, the environments and their names, and whether
  the deploy **copies over the old folder without deleting it** (IIS deploys often do).
- **Startup code that loads every DLL in the bin folder** (module loaders, plugin scanners). It crashes
  when a removed package leaves its DLL behind on the server.
- **Repo rules**: branches, pull requests, commit style, tests.

## 2. Plan

Show a short plan:

1. **What the user does in Flogger** (you can't sign in): [flogger-setup.md](flogger-setup.md).
2. **Service names**, one per process: `<app>-api`, `<app>-worker`, `<app>-bff`, `<app>-web` (browser).
   One project per system; services are told apart by name.
3. **What each service sends** (logs, traces, errors, events), and what you will turn down to keep it quiet.
4. **Settings per environment**: the exact keys and values to add (environment, key, service name,
   sample rate). In production, start with `TracesSampleRate` 0.1; errors are always sent.
5. **Releases** from CI ([ci-releases.md](ci-releases.md)) and **business events** ([events.md](events.md)).
6. **What you will remove** (an old sink or APM tool) and what that means on the servers.

One pull request per repo. Backend first, then UI, then releases.

## 3. Instrument

Stack guides with exact code:

- .NET, Serilog, Hangfire, SQL Server, workers: [dotnet.md](dotnet.md), with [templates/FloggerJobFilter.cs](templates/FloggerJobFilter.cs)
- React, React 17, React with a C# API or a BFF: [react.md](react.md)
- Next.js: [nextjs.md](nextjs.md)
- Releases from CI: [ci-releases.md](ci-releases.md)
- Product events: [events.md](events.md)
- Alerts, after data arrives: [alerts-dashboards.md](alerts-dashboards.md)
- Dashboards, after data arrives: [dashboards.md](dashboards.md)

**Rules that apply everywhere**

1. **Off until there is a key.** With no key the app behaves exactly as before, so the change can ship
   before anyone creates a key.
2. **Never break the app.** Don't await Flogger on a request path. A Flogger CI step never fails a deploy.
3. **Only real problems become issues.** A 4xx (validation, not found, forbidden) is a warning log, not
   an issue. Report 5xx and crashes. Hangfire: only the last failed attempt.
4. **Keep it quiet.** Framework logs at Warning; "request started/finished" and "handling X" at Debug;
   no trace for each poll of a background loop; no trace for static files, API docs or health checks.
5. **No personal data or secrets.** Ids, counts and statuses only. No emails, phone numbers, names,
   tokens or message bodies. Leave query strings out of what you send (SignalR puts its token there).
6. **Release = the deployed version**, the same value in the app and in the CI release step.
7. **One tool.** When Flogger replaces Seq, New Relic or alert emails the app sends itself, remove the
   old one (Flogger alerts can go to email, Slack and Teams). Don't run both.
8. **Removing a package can break an IIS deploy.** If the deploy doesn't clean the folder and the app
   loads every DLL in it, the leftover DLL crashes startup. Make the loader skip DLLs it can't load, and
   tell the user which files to delete on the servers ([verify.md](verify.md)).
9. **Don't touch what you weren't asked to.** Auth, token signing and keys shared with other systems stay
   as they are, even if they look wrong. Point out problems (such as secrets committed to the repo) instead.
10. **Small and plain.** Few comments, the repo's style. Build, lint and test before committing. Work on a branch.

## 4. Verify

A green build is not proof. Follow [verify.md](verify.md): run the app locally against a fake or real
endpoint when you can, then after deploy check that each service arrives, the browser and API share one
trace, 4xx calls create no issues, and the release appears. It also lists problems seen in practice.

## Hand-off

Finish with:

- the pull requests, each with a short `FLOGGER.md` (or README section) in the repo: service names,
  settings, where they live per environment, and how to check it works;
- the settings the user must add, per environment, ready to paste;
- the CI secret and variable to add (`FLOGGER_API_KEY`, `FLOGGER_PROJECT_ID`);
- anything to do on servers (files to delete, old settings such as `Seq` entries to remove);
- how to check it in Flogger, the alerts ([alerts-dashboards.md](alerts-dashboards.md)) and dashboards
  ([dashboards.md](dashboards.md)) to add:
  each new service gets its own "failing" rule;

Don't approve or start deployments unless the user asks. You can watch the runs and report. Older runs
still waiting for approval can hold up the new ones (one deploy at a time per environment): list them,
and cancel them only when the user agrees.
