# Switchyard OpenFeature Provider for Node.js

Server-side provider for `@openfeature/server-sdk`, targeting the applicable
OpenFeature Provider specification 0.8.0 requirements.

```ts
import { OpenFeature } from "@openfeature/server-sdk";
import { SwitchyardOpenFeatureProvider } from "@switchyard/openfeature-provider";

await OpenFeature.setProviderAndWait(new SwitchyardOpenFeatureProvider({
  apiKey: process.env.SWITCHYARD_SDK_KEY!,
  baseUrl: process.env.SWITCHYARD_URL!,
}));
```

The provider resolves boolean, string, number and object flags; forwards dynamic
evaluation context; exposes variant, reason and Switchyard version metadata; and
emits configuration, stale, error and recovery events. `DEFAULT`,
`FLAG_DISABLED`, percentage and targeting results map to the corresponding
OpenFeature standard reasons.

Network failure returns the application default with `ERROR` and `GENERAL`.
Previously cached Switchyard values return `CACHED`. Call `OpenFeature.close()`
on application shutdown.

The executable requirement matrix is documented in
`docs/openfeature-conformance.md`. Publication in the upstream OpenFeature
provider catalog requires a released public artifact and external project review;
that external endorsement is not claimed by this repository.
