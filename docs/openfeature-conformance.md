# OpenFeature provider conformance

Switchyard's Node provider targets the applicable requirements of the
OpenFeature Provider specification **0.8.0**, the version listed for the Node
server SDK used by the project. Evidence runs through the official
`@openfeature/server-sdk` 1.22.0 rather than a parallel imitation.

| Requirement | Status | Executable evidence |
| --- | --- | --- |
| 2.1.1 provider metadata | Pass | Stable provider name and `runsOn = "server"` |
| 2.2.1 resolution interface | Pass | Boolean, string, number and object methods |
| 2.2.2.1 typed resolution | Pass | All four SDK evaluation APIs resolve expected types |
| 2.2.3 resolved value | Pass | Normal results contain the server value |
| 2.2.4 variant | Pass | Switchyard variant is retained |
| 2.2.5 reason | Pass | Default, disabled, targeting, split, cached and error mappings |
| 2.2.6 no normal error code | Pass | Successful details omit error fields |
| 2.2.7 abnormal execution | Pass | Fallback produces `ERROR`, `GENERAL` and a bounded message |
| 2.2.8 generics | Pass | Object resolution preserves `JsonValue` generic type |
| 2.2.9–2.2.10 metadata | Pass | Numeric Switchyard version and source metadata |
| 2.3 provider hook mechanism | Pass via SDK | Provider implements the upstream interface; hooks use the official SDK lifecycle |
| 2.3.2 normal error message | Pass | Normal details omit error messages |
| 2.4 initialization | Pass | Initial context is forwarded and the data client starts before evaluation |
| 2.5 shutdown | Pass | Owned resources close; listeners detach; repeated close is safe |
| Events | Pass | Configuration changed, stale, error and recovered-ready events |
| 2.6 context reconciliation | Not applicable | Dynamic context is forwarded for every evaluation |
| Tracking | Not implemented | The data plane has evaluation telemetry, not a general business-event ingestion contract |

Run the evidence with:

```bash
pnpm --filter @switchyard/openfeature-provider test
```

This is repository-level conformance evidence, not an external certification.
An upstream catalog listing still requires publishing a public semantically
versioned package and completing the OpenFeature project's review process.
