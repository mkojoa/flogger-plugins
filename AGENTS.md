# Flogger for AI coding agents

Any coding agent (Claude Code, Codex, Cursor, Copilot, Windsurf, Gemini CLI and others) can use this
repo to add Flogger to an app. Claude Code users can install the plugin (see [README.md](README.md));
other agents read the same files directly.

**Start here:** [plugins/flogger/skills/integrate/SKILL.md](plugins/flogger/skills/integrate/SKILL.md).
It links to one guide per stack. Read the one that matches the app before writing code.

## The short version

1. **Survey, plan, then code.** Read the app, show the user a plan, wait for a yes.
2. **Off without a key.** No ingestion key: the app runs exactly as before.
3. **Never break the app.** No awaiting Flogger in requests; Flogger CI steps never fail a deploy.
4. **Issues are for real problems.** 5xx and crashes, not 400/404/409. Hangfire: last attempt only.
5. **Quiet by default.** Framework logs at Warning; no trace per idle poll, static file, docs page or
   health check; production traces sampled at 0.1.
6. **No personal data, no secrets, no query strings** in anything sent.
7. **One tool.** Remove Seq, New Relic or the app's own alert emails when Flogger replaces them, and
   tell the user what to clean up on the servers (leftover DLLs, old settings).
8. **Same version everywhere**: the release in the app equals the one CI reports.
9. **Don't change what you weren't asked to** (auth, signing keys, other teams' code).
10. **Prove it.** Run it against a fake endpoint before merging; check real data after deploy.
11. **Business events are few and counted.** One event per batch with counts, duplicates apart; no
    personal data. Dashboards sum the `count`.

## Guides

| Guide | For |
|---|---|
| [flogger-setup.md](plugins/flogger/skills/integrate/flogger-setup.md) | What the user does in Flogger: project, keys, where each value goes |
| [dotnet.md](plugins/flogger/skills/integrate/dotnet.md) | ASP.NET Core, workers, Serilog, Hangfire, SQL Server, error middleware, noise, removing Seq |
| [react.md](plugins/flogger/skills/integrate/react.md) | React 18+, React 17 and BFFs, React with a C# API |
| [nextjs.md](plugins/flogger/skills/integrate/nextjs.md) | Next.js server and browser |
| [ci-releases.md](plugins/flogger/skills/integrate/ci-releases.md) | Reporting deploys from GitHub Actions and Azure DevOps |
| [events.md](plugins/flogger/skills/integrate/events.md) | Business events without personal data, counted batches |
| [alerts-dashboards.md](plugins/flogger/skills/integrate/alerts-dashboards.md) | Alert rules and FQL queries, one rule per service |
| [dashboards.md](plugins/flogger/skills/integrate/dashboards.md) | Dashboards: check the data, test every widget, the full set |
| [verify.md](plugins/flogger/skills/integrate/verify.md) | Checks before and after deploy, and known problems with fixes |

To point another agent at these rules permanently, copy this file into the app's repo as `AGENTS.md`
(or add a line to the agent's rules file: "For Flogger, follow https://github.com/mkojoa/flogger-plugins/blob/master/AGENTS.md").
