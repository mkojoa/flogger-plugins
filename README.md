# Flogger plugins for Claude Code

A Claude Code plugin that connects your app to [Flogger](https://flogger.persol-enterprise.com):
logs, traces, errors, background jobs, releases and product events.

Ask Claude to "add Flogger to this app" (or run `/flogger:integrate`). Claude will:

1. **Survey** the app: stack, logging, background jobs, how it builds and deploys.
2. **Plan**: show what it will change and what you need to do in Flogger, and wait for your go-ahead.
3. **Instrument** it on a branch, so it stays off until a key is set.
4. **Verify** that data arrives: every service, a browser-to-API trace, jobs, releases and events.

Supported today: **ASP.NET Core and .NET worker services** (Serilog, Hangfire, SQL Server), **React**
(Vite, Create React App, React Router, React 17 through `@flogger/browser`), **React with a C# API**, a
**BFF** or the **ASP.NET Core + React template**, **Next.js 15 and 16** (server and browser), and
releases from **GitHub Actions** or **Azure DevOps**.

The guides include what we learned rolling Flogger out across a system of APIs, workers and portals:
keeping it quiet, only real errors as issues, SQL tracing, replacing Seq and New Relic, business
events and dashboards, alerts that fire when they should, and the deploy problems that came with it.

## Other AI agents

Not using Claude Code? Point Codex, Cursor, Copilot or any other agent at [AGENTS.md](AGENTS.md). It
holds the same rules in short form and links to the same guides.

## Install

In Claude Code:

```
/plugin marketplace add mkojoa/flogger-plugins
/plugin install flogger@flogger-plugins
```

Or from a terminal:

```sh
claude plugin marketplace add mkojoa/flogger-plugins
claude plugin install flogger@flogger-plugins
```

## Update

Updates are not automatic for this marketplace. To get the latest version:

```
/plugin marketplace update flogger-plugins
```

Or turn on auto-update for it in `/plugin` → Marketplaces.

## What you need

- A Flogger account. Claude can't sign in to Flogger, so it tells you when to create the project,
  ingestion key and (for releases) an API key, and where each one goes.
- Your repo's usual access to change CI variables and secrets.

## Contents

```
AGENTS.md               the short version, for any AI agent
plugins/flogger/skills/integrate/
├── SKILL.md            the playbook: survey → plan → instrument → verify
├── flogger-setup.md    dashboard steps: project, keys, where each value goes
├── dotnet.md           ASP.NET Core, workers, Serilog, Hangfire, SQL Server, noise
├── nextjs.md           server and browser, error pages, Docker build args
├── react.md            React SPAs, React 17 and BFFs, React + C# API, the ASP.NET Core + React template
├── ci-releases.md      release reporting from GitHub Actions and Azure DevOps
├── events.md           choosing business events, counted batches, keeping personal data out
├── alerts-dashboards.md alert rules and queries
├── dashboards.md       dashboards: data checks, widget rules, the full set
├── verify.md           checklist and known problems
└── templates/FloggerJobFilter.cs
```

## Contributing

Edit the files under `plugins/flogger/skills/integrate/`, bump `version` in
`plugins/flogger/.claude-plugin/plugin.json`, then check:

```sh
claude plugin validate .
```
