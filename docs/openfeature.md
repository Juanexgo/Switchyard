# OpenFeature provider

`@switchyard/openfeature-provider` implements and tests the applicable
OpenFeature Provider specification 0.8.0 contract against
`@openfeature/server-sdk` 1.22.0. The exact normative matrix is recorded in
`docs/openfeature-conformance.md`.

```ts
import { OpenFeature } from "@openfeature/server-sdk";
import { SwitchyardOpenFeatureProvider } from "@switchyard/openfeature-provider";

await OpenFeature.setProviderAndWait(new SwitchyardOpenFeatureProvider({
  apiKey: process.env.SWITCHYARD_SDK_KEY!,
  baseUrl: process.env.SWITCHYARD_URL!,
}));

const client = OpenFeature.getClient();
const details = await client.getBooleanDetails(
  "new-checkout",
  false,
  { targetingKey: "user-123", country: "MX" },
);
```

Implemented and contract-tested:

- boolean, string, number, and JSON/object resolution methods required by the
  server `Provider` interface;
- OpenFeature evaluation context forwarding, including `targetingKey`;
- value, variant, reason, configuration version metadata, and cache-source mapping;
- Switchyard default, disabled, targeting and percentage results mapped to
  `DEFAULT`, `DISABLED`, `TARGETING_MATCH` and `SPLIT`;
- cache results mapped to `CACHED`, and unavailable-service fallback to
  `ERROR` / `GENERAL`;
- initialization through `setProviderAndWait`, initial context forwarding and
  idempotent owned-client shutdown;
- configuration-changed, stale, error and recovery-ready provider events.

External or intentionally unsupported:

- business-event tracking, because Switchyard currently exposes evaluation
  telemetry rather than a general tracking ingestion API;
- OFREP, which is a separate remote-evaluation protocol rather than a provider
  interface requirement;
- client-side/web provider compatibility (this package targets the Node server SDK).
- upstream provider-catalog endorsement, which requires a public package and
  review outside this local repository.

Switchyard custom reasons can appear when no standard mapping is required. During
an outage, OpenFeature receives the application default with explicit error fields;
the underlying Switchyard client may instead return a previously successful cached
value with reason `CACHED`.
