# Switchyard SDKs

## Node

The workspace package `@switchyard/node` targets Node.js 24 and runtimes with a
standards-compatible Fetch API. Initialize one client per application process:

```ts
import { createSwitchyardClient } from "@switchyard/node";

const client = createSwitchyardClient({
  apiKey: process.env.SWITCHYARD_SDK_KEY!,
  baseUrl: process.env.SWITCHYARD_URL!,
  timeoutMs: 2_000,
  maxRetries: 2,
  pollingIntervalMs: 30_000,
  logLevel: "warn",
});

const enabled = await client.getBooleanValue("new-checkout", false, {
  targetingKey: "user-123",
  email: "juan@example.com",
  country: "MX",
  plan: "pro",
});
```

The client supports boolean, string, number, and JSON values. It stores successful
evaluations by flag plus context, returns a fresh cached value without network I/O,
and keeps the last successful value as a stale fallback during an outage. If no
cached value exists, it returns the fallback supplied by the caller. Requests use
an abortable timeout and at most `maxRetries`; retries use a short bounded linear
delay. SDK evaluation never waits for analytic persistence.

Polling refreshes every observed flag. An authenticated fetch stream to
`GET /api/sdk/stream` triggers an immediate refresh after configuration changes;
the SDK reconnects after an EOF or network error. `onChange` and `onStateChange`
expose reactive updates and the states `connecting`, `connected`, `degraded`,
`offline`, and `closed`. Call `close()` during process shutdown.

## React

`@switchyard/react` uses the same client and does not duplicate evaluation logic:

```tsx
<SwitchyardProvider client={client} context={{ targetingKey: user.id }}>
  <Checkout />
</SwitchyardProvider>

function Checkout() {
  const flag = useBooleanFlag("new-checkout", false);
  if (flag.isLoading) return <CheckoutSkeleton />;
  return flag.value ? <NewCheckout /> : <ClassicCheckout />;
}
```

`useFeatureFlag` handles all supported types; `useBooleanFlag` is the typed boolean
convenience hook. Each hook returns `value`, `isLoading`, `error`, and evaluation
`details`. Provider context changes cause a new context-qualified evaluation, and
SSE/polling changes update mounted consumers without a deployment or page reload.

## Python

`switchyard-python` is a dependency-free server SDK for Python 3.11 and newer:

```python
from switchyard import SwitchyardClient

with SwitchyardClient(
    api_key=os.environ["SWITCHYARD_SDK_KEY"],
    base_url=os.environ["SWITCHYARD_URL"],
    timeout=2.0,
    max_retries=2,
) as client:
    details = client.get_details(
        "new-checkout",
        False,
        {"targetingKey": "user-123", "country": "MX"},
    )
```

Boolean, string, numeric and JSON methods share context-aware caching, bounded
timeouts/retries, stale-cache and caller fallback behavior. Optional polling and
authenticated SSE refresh observed flags; change/state listeners expose reactive
updates and connection states. The client is thread-safe and `close()` stops its
background work idempotently.

Run its local and opt-in live contract suites with `pnpm test:python`.

## Errors and operational limits

- HTTP 401 indicates a missing, revoked, or environment-mismatched SDK key.
- HTTP 404 indicates that the active flag is absent from that key's environment.
- Type mismatches, timeouts, non-success responses, and malformed responses use
  stale cache or the caller fallback and move connection state to degraded/offline.
- Direct browser use exposes an environment SDK key to the application user.
  Treat such keys as data-plane credentials scoped to one environment, never as
  management credentials. `demo-store` instead sends SDK traffic through narrow
  same-origin evaluation/SSE routes that inject the credential server-side.
- The Phase 4 stream hub is process-local. Polling provides eventual refresh when
  an SDK and a management write reach different API replicas; Redis-backed
  cross-replica publication is Phase 5.
