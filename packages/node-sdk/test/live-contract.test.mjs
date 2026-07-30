import { expect, test } from "vitest";
import { createSwitchyardClient } from "../dist/index.js";

test.skipIf(process.env.SWITCHYARD_LIVE_CONTRACT !== "1")("live SDK/API contract", async () => {
  const client = createSwitchyardClient({
    apiKey: process.env.SWITCHYARD_LIVE_API_KEY ?? "sy_sdk_demo00000001_local-development-demo-key-change-me",
    baseUrl: process.env.SWITCHYARD_LIVE_URL ?? "http://localhost:8080",
    pollingIntervalMs: 0,
    streaming: false,
  });
  const details = await client.getDetails("new-checkout", false, { targetingKey: "user-123", email: "juan@example.com", country: "MX", plan: "pro" });
  expect(details.flagKey).toBe("new-checkout"); expect(typeof details.value).toBe("boolean"); expect(details.source).not.toBe("fallback"); expect(details.version).toBeGreaterThanOrEqual(1);
  client.close();
});
