# Next.js (15 and 16, App Router)

One package for the server, Edge and the browser:

```sh
pnpm add @flogger/nextjs     # or npm install / yarn add, whatever the repo uses
```

Commit the lockfile change. Check the diff only adds Flogger and its OpenTelemetry dependencies.

## Server: `instrumentation.ts`

In the project root (or `src/` if the app uses it). Guard on the key so a missing key is silent:

```ts
import { onRequestError as floggerOnRequestError, registerFlogger } from "@flogger/nextjs/server";

// Server traces, logs and errors go to Flogger only when FLOGGER_KEY is set.
const enabled = !!process.env.FLOGGER_KEY;

export function register() {
  if (enabled) registerFlogger({ service: "myapp-ui" });
}

export const onRequestError: typeof floggerOnRequestError = async (...args) => {
  if (enabled) await floggerOnRequestError(...args);
};
```

`registerFlogger` reads `FLOGGER_KEY`, `FLOGGER_ENDPOINT`, `FLOGGER_ENVIRONMENT` and `FLOGGER_RELEASE`
from the environment at **runtime**, so these go in the container's environment, not the build:

```yaml
# docker-compose (ui service)
environment:
  FLOGGER_KEY: ${FLOGGER_INGESTION_KEY:-}
  FLOGGER_ENDPOINT: ${FLOGGER_ENDPOINT:-https://flogger.persol-enterprise.com}
  FLOGGER_ENVIRONMENT: production
  FLOGGER_RELEASE: ${UI_IMAGE_TAG:-}
```

If server code calls the backend with `fetch`, pass `tracePropagationTargets: ["http://api:8080"]` (the
internal URL) so those calls join the trace.

## Browser: `instrumentation-client.ts`

Next.js 15.3+ runs this file in the browser before the app starts.

```ts
import { init } from "@flogger/nextjs";

// Baked in at build time; empty means the browser sends nothing.
const key = process.env.NEXT_PUBLIC_FLOGGER_KEY;

if (key) {
  init({
    key,
    service: "myapp-ui-browser",
    release: process.env.NEXT_PUBLIC_FLOGGER_RELEASE || undefined,
    environment: process.env.NODE_ENV,
  });
}

export { onRouterTransitionStart } from "@flogger/nextjs";
```

This sends page loads, route changes, fetch/XHR spans, Web Vitals, unhandled errors and `page.view`
events. Same-origin requests (for example `/api/...` through nginx) carry `traceparent` by default, so a
click and the API call it makes form one trace. If the API is on **another origin**, add
`tracePropagationTargets: ["https://api.example.com"]` and make sure the API's CORS policy allows the
`traceparent` request header, or the browser blocks those calls.

If the site sends a Content Security Policy, add the Flogger endpoint to `connect-src`.

## Route names: root `app/layout.tsx`

```tsx
import { FloggerRouteNames } from "@flogger/nextjs";
// inside <body>, before the app's providers:
<FloggerRouteNames />
```

Pages are then grouped by template (`/orders/[id]`) instead of one entry per id.

## Error pages

Render errors reach Flogger only through the error boundary files. If the app has none, add them. Keep
the app's own look: reuse its existing error component if there is one.

`app/error.tsx`:

```tsx
"use client";

import { useCaptureRouterError } from "@flogger/nextjs";
import { ErrorState } from "@/components/ui/error-state"; // the app's own component, if it has one

export default function Error({ error, reset }: { error: Error & { digest?: string }; reset: () => void }) {
  useCaptureRouterError(error);
  return <ErrorState description="This page hit an unexpected error." onRetry={reset} />;
}
```

`app/global-error.tsx` (renders its own `<html>` and `<body>`):

```tsx
"use client";

import { FloggerErrorPage } from "@flogger/nextjs";

export default function GlobalError(props: { error: Error & { digest?: string }; reset: () => void }) {
  return <FloggerErrorPage global {...props} />;
}
```

If the app already has these files, add `useCaptureRouterError(error)` to them instead of replacing them.

## Users and product events in the browser

```ts
import { setUser, track } from "@flogger/nextjs";

setUser({ id: me.id });          // after sign-in; setUser(null) on sign-out. Ids only, never emails.
track("report.exported", { format: "csv", rows: 120 });
```

## Build: the browser key is baked in

`NEXT_PUBLIC_*` values are replaced at **build** time. In a Docker build they must be build args.

`Dockerfile` (build stage, next to any existing `NEXT_PUBLIC_*` args):

```dockerfile
# Flogger browser key and release; empty key = the browser sends nothing.
ARG NEXT_PUBLIC_FLOGGER_KEY=""
ARG NEXT_PUBLIC_FLOGGER_RELEASE=""
ENV NEXT_PUBLIC_FLOGGER_KEY=$NEXT_PUBLIC_FLOGGER_KEY \
    NEXT_PUBLIC_FLOGGER_RELEASE=$NEXT_PUBLIC_FLOGGER_RELEASE
```

GitHub Actions (`docker/build-push-action`):

```yaml
build-args: |
  NEXT_PUBLIC_FLOGGER_KEY=${{ vars.FLOGGER_INGESTION_KEY }}
  NEXT_PUBLIC_FLOGGER_RELEASE=${{ steps.meta.outputs.tag }}
```

Azure DevOps (`Docker@2` task with `command: build`):

```yaml
arguments: >-
  --build-arg NEXT_PUBLIC_FLOGGER_KEY=$(FLOGGER_INGESTION_KEY)
  --build-arg NEXT_PUBLIC_FLOGGER_RELEASE=$(Build.SourceVersion)
```

The key is public by design (it can only send data), so a plain variable is fine; it does not need to be
a secret. The image must be **rebuilt** after the variable is set.

For local `docker compose build`, add `NEXT_PUBLIC_FLOGGER_KEY: ${FLOGGER_INGESTION_KEY:-}` under the ui
service's `build.args`.

## Check before committing

Run the repo's lint, `tsc --noEmit` and a production build (`next build`) with a dummy
`NEXT_PUBLIC_FLOGGER_KEY`. Then start the build with `FLOGGER_KEY` set and `FLOGGER_ENDPOINT` pointing at a
closed port (for example `http://127.0.0.1:9`) and load a few pages: they must still render normally.
