# React (Vite, Create React App, React Router), with or without a C# back end

`@flogger/react` is the browser SDK plus a provider, an error boundary, a user hook and React Router
route names. React 18 or later.

```sh
pnpm add @flogger/react     # or npm / yarn, whatever the repo uses
```

For Next.js use [nextjs.md](nextjs.md) instead.

## Entry point (`main.tsx` / `index.tsx`)

Render the provider only when there is a key, so a build without one sends nothing:

```tsx
import { createRoot } from "react-dom/client";
import { FloggerErrorBoundary, FloggerProvider } from "@flogger/react";

// Baked in at build time; empty means the browser sends nothing.
const floggerKey = import.meta.env.VITE_FLOGGER_KEY;

const app = (
  <FloggerErrorBoundary fallback={({ resetError }) => <ErrorPage onRetry={resetError} />}>
    <App />
  </FloggerErrorBoundary>
);

createRoot(document.getElementById("root")!).render(
  floggerKey ? (
    <FloggerProvider
      options={{
        key: floggerKey,
        service: "myapp-web",
        release: import.meta.env.VITE_FLOGGER_RELEASE || undefined,
        environment: import.meta.env.MODE,
      }}
    >
      {app}
    </FloggerProvider>
  ) : (
    app
  ),
);
```

Use the app's own error page or component as the fallback. The error boundary still renders it with no
key; it just doesn't send anything. Errors in event handlers and async code are not caught by error
boundaries; they still reach Flogger through `window.onerror` and unhandled rejections.

Env prefixes: Vite `import.meta.env.VITE_*`, Create React App `process.env.REACT_APP_*`. Add the variable
to the app's `vite-env.d.ts` (`readonly VITE_FLOGGER_KEY?: string`) if it declares env types.

What this sends: page loads, route changes, fetch/XHR spans, Web Vitals, unhandled errors, render errors
with the React component stack, and `page.view` events.

## Route names (React Router v6 and v7)

Without this, every `/orders/42` is a separate page in Flogger. With `<Routes>`:

```tsx
import { FloggerRoutes } from "@flogger/react/router";

<BrowserRouter>
  <FloggerRoutes>            {/* instead of <Routes> */}
    <Route path="/" element={<Home />} />
    <Route path="/orders/:id" element={<Order />} />
  </FloggerRoutes>
</BrowserRouter>
```

With a routes array (`createBrowserRouter`, `useRoutes`), call the hook in the root layout:

```tsx
import { useFloggerRouter } from "@flogger/react/router";

function Root() {
  useFloggerRouter(routes);  // the same array given to createBrowserRouter
  return <Outlet />;
}
```

Other routers: `useFloggerRoute("/orders/:id")` in each page component.

## User and events

```tsx
import { track, useFloggerUser } from "@flogger/react";

const { user } = useAuth();
useFloggerUser(user ? { id: user.id } : null);   // ids only, never emails

track("report.exported", { format: "csv", rows: 120 });
```

## The key is baked in at build time

The value is compiled into the JavaScript bundle when the app is built, so it must be present in the
**build** environment (CI or the Docker build stage), not only on the server. Same key as the back end;
store it as a plain CI variable (it can only send data).

GitHub Actions, building directly:

```yaml
- run: npm run build
  env:
    VITE_FLOGGER_KEY: ${{ vars.FLOGGER_INGESTION_KEY }}
    VITE_FLOGGER_RELEASE: ${{ github.sha }}
```

Docker build stage:

```dockerfile
ARG VITE_FLOGGER_KEY=""
ARG VITE_FLOGGER_RELEASE=""
ENV VITE_FLOGGER_KEY=$VITE_FLOGGER_KEY VITE_FLOGGER_RELEASE=$VITE_FLOGGER_RELEASE
RUN npm run build
```

Azure DevOps: map `VITE_FLOGGER_KEY: $(FLOGGER_INGESTION_KEY)` in the build step's `env:`, or pass
`--build-arg` to `Docker@2`. See [ci-releases.md](ci-releases.md) for the release step, and use the same
version for `VITE_FLOGGER_RELEASE` and the back end's `Flogger:Release`.

## With a C# back end

Name the services `<app>-web` (browser) and `<app>-api` (.NET), same key, one project. Set up the .NET
side with [dotnet.md](dotnet.md). How the browser reaches the API decides the rest.

### A. One app: the ASP.NET Core + React template

The .NET 8+ "React and ASP.NET Core" template has `MyApp.Server` (ASP.NET Core) and `myapp.client`
(Vite). `dotnet publish` of the server project builds the client and copies it into `wwwroot`, so the
site and the API share one origin.

- **Tracing works with no extra settings.** Same-origin `fetch("/api/...")` carries `traceparent`, so a
  click and its API call are one trace. In development the Vite proxy forwards the header too.
- **The Vite build runs inside `dotnet publish`**, so `VITE_FLOGGER_KEY` must be set in the environment of
  the step (or Docker stage) that runs `dotnet publish`, not just at runtime:

  ```dockerfile
  # build stage of the server's Dockerfile
  ARG VITE_FLOGGER_KEY=""
  ARG VITE_FLOGGER_RELEASE=""
  ENV VITE_FLOGGER_KEY=$VITE_FLOGGER_KEY VITE_FLOGGER_RELEASE=$VITE_FLOGGER_RELEASE
  RUN dotnet publish "MyApp.Server/MyApp.Server.csproj" -c Release -o /app/publish
  ```

  The template's Dockerfile needs Node in the build image for the client build; keep what it has.
- **One deploy, one release.** Report one release per deploy; the browser and API share the version.
- The runtime key for the .NET side still comes from the server's environment (`Flogger__IngestionKey`).

The older template (.NET 6/7, `dotnet new react`) has a `ClientApp/` folder built with Create React
App or Vite during publish: same rules, with `REACT_APP_FLOGGER_KEY` for Create React App.

If `MapFallbackToFile("/index.html")` serves the SPA, keep `app.UseFlogger()` before it; requests for
static files are traced like any other, so consider ignoring them:
`AddAspNetCore(o => o.IgnoredPaths.Add("/assets"))`.

### B. Separate apps: React calls a C# API on another origin

For example `https://app.example.com` (static site, nginx, Azure Static Web Apps) calling
`https://api.example.com`.

1. Tell the browser SDK to send `traceparent` to the API:

   ```tsx
   options={{ key: floggerKey, service: "myapp-web", tracePropagationTargets: ["https://api.example.com"] }}
   ```

2. Let the API's CORS policy accept the header, or the browser blocks every API call:

   ```csharp
   builder.Services.AddCors(o => o.AddPolicy("web", p => p
       .WithOrigins("https://app.example.com")
       .WithHeaders("Content-Type", "Authorization", "traceparent", "tracestate")  // or AllowAnyHeader()
       .AllowAnyMethod()));
   ```

   If the policy already uses `AllowAnyHeader()`, nothing changes. Check the preflight after deploy:
   `curl -X OPTIONS https://api.example.com/api/x -H "Origin: https://app.example.com" -H
   "Access-Control-Request-Method: GET" -H "Access-Control-Request-Headers: traceparent" -i` must list
   `traceparent` (or `*`) in `Access-Control-Allow-Headers`.
3. If the ingestion key has **Allowed origins**, add the web app's origin.
4. The two apps usually deploy separately, so each reports its own release from its own pipeline. Use
   the same project id; versions can differ.

If the React app uses a dev proxy (Vite `server.proxy`) locally and another origin in production, test
the trace in production, where the CORS rule matters.

## Check before committing

Run the repo's lint, type-check and production build with a dummy `VITE_FLOGGER_KEY`, then search the
built bundle for `flg_` to confirm the key is baked in (and absent from a build without it). Serve the
build with Flogger's endpoint unreachable and load a few routes: the app must work normally.
