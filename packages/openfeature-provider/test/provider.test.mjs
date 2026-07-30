import { createServer } from "node:http";
import { expect, test } from "vitest";
import { OpenFeature } from "@openfeature/server-sdk";
import { SwitchyardOpenFeatureProvider } from "../dist/index.js";

test("evaluates through the official OpenFeature server SDK", async () => {
  const server = createServer(async (request, response) => {
    if (request.url === "/api/sdk/stream") { response.writeHead(200, { "Content-Type": "text/event-stream" }); response.write("event: ready\ndata: {}\n\n"); return; }
    let body = ""; for await (const chunk of request) body += chunk;
    const input = JSON.parse(body); expect(input.context.targetingKey).toBe("openfeature-user");
    response.writeHead(200, { "Content-Type": "application/json" }); response.end(JSON.stringify({ flagKey: input.flagKey, value: true, variant: "targeted", reason: "TARGETING_MATCH", version: 4 }));
  });
  await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
  const address = server.address();
  await OpenFeature.setProviderAndWait(new SwitchyardOpenFeatureProvider({ apiKey: "test", baseUrl: `http://127.0.0.1:${address.port}`, streaming: false, pollingIntervalMs: 0 }));
  const details = await OpenFeature.getClient().getBooleanDetails("new-checkout", false, { targetingKey: "openfeature-user" });
  expect(details.value).toBe(true); expect(details.reason).toBe("TARGETING_MATCH"); expect(details.flagMetadata.switchyardVersion).toBe(4);
  await OpenFeature.clearProviders(); await new Promise(resolve => server.close(resolve));
});
