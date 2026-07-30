import { createServer } from "node:http";
import { afterEach, expect, test } from "vitest";
import { createSwitchyardClient } from "../dist/index.js";

const resources = [];
afterEach(async () => {
  while (resources.length) {
    const resource = resources.pop();
    if (resource?.close) await resource.close();
  }
});

async function server(handler) {
  const instance = createServer(handler);
  await new Promise(resolve => instance.listen(0, "127.0.0.1", resolve));
  const address = instance.address();
  resources.push({ close: () => new Promise(resolve => instance.close(resolve)) });
  return { instance, url: `http://127.0.0.1:${address.port}` };
}

function evaluation(value, version = 1) { return { flagKey: "new-checkout", value, variant: value ? "enabled" : "disabled", reason: "DEFAULT", version }; }

test("evaluates typed values, caches them, and sends the context contract", async () => {
  let calls = 0; let received;
  const api = await server(async (request, response) => {
    if (request.url === "/api/sdk/stream") { response.writeHead(200, { "Content-Type": "text/event-stream" }); response.write("event: ready\ndata: {}\n\n"); return; }
    calls++; let body = ""; for await (const chunk of request) body += chunk; received = JSON.parse(body);
    response.writeHead(200, { "Content-Type": "application/json" }); response.end(JSON.stringify(evaluation(true, 7)));
  });
  const client = createSwitchyardClient({ apiKey: "key", baseUrl: api.url, context: { plan: "pro" }, pollingIntervalMs: 0 }); resources.push(client);
  expect(await client.getBooleanValue("new-checkout", false, { targetingKey: "user-1" })).toBe(true);
  expect(await client.getBooleanValue("new-checkout", false, { targetingKey: "user-1" })).toBe(true);
  expect(calls).toBe(1); expect(received).toEqual({ flagKey: "new-checkout", context: { plan: "pro", targetingKey: "user-1" } });
});

test("bounds retries and returns the caller fallback during an outage", async () => {
  let calls = 0;
  const api = await server((_request, response) => { calls++; response.writeHead(503); response.end(); });
  const client = createSwitchyardClient({ apiKey: "key", baseUrl: api.url, maxRetries: 2, retryDelayMs: 1, streaming: false, pollingIntervalMs: 0, logLevel: "silent" }); resources.push(client);
  const details = await client.getDetails("new-checkout", false, { targetingKey: "user-2" });
  expect(calls).toBe(3); expect(details.value).toBe(false); expect(details.source).toBe("fallback"); expect(client.state).toBe("offline");
});

test("serves stale cache when the server later fails", async () => {
  let healthy = true;
  const api = await server((_request, response) => { response.writeHead(healthy ? 200 : 503, { "Content-Type": "application/json" }); response.end(healthy ? JSON.stringify(evaluation(true)) : ""); });
  const client = createSwitchyardClient({ apiKey: "key", baseUrl: api.url, maxRetries: 0, cacheTtlMs: 1, streaming: false, pollingIntervalMs: 0, logLevel: "silent" }); resources.push(client);
  expect(await client.getBooleanValue("new-checkout", false)).toBe(true);
  healthy = false; await new Promise(resolve => setTimeout(resolve, 3));
  const details = await client.getDetails("new-checkout", false);
  expect(details.value).toBe(true); expect(details.source).toBe("cache"); expect(client.state).toBe("degraded");
});

test("reconnects an ended SSE stream and refreshes observed flags", async () => {
  let streams = 0; let value = false; let evaluations = 0;
  const api = await server((request, response) => {
    if (request.url === "/api/sdk/stream") {
      streams++; response.writeHead(200, { "Content-Type": "text/event-stream" });
      if (streams === 1) { response.end("event: ready\ndata: {}\n\n"); return; }
      response.write("event: configuration\ndata: {}\n\n"); return;
    }
    evaluations++; response.writeHead(200, { "Content-Type": "application/json" }); response.end(JSON.stringify(evaluation(value, value ? 2 : 1)));
  });
  const client = createSwitchyardClient({ apiKey: "key", baseUrl: api.url, cacheTtlMs: 60_000, pollingIntervalMs: 0, streamReconnectDelayMs: 5, logLevel: "silent" }); resources.push(client);
  expect(await client.getBooleanValue("new-checkout", false)).toBe(false); value = true;
  await new Promise((resolve, reject) => { const timeout = setTimeout(() => reject(new Error("SSE refresh timed out")), 1_000); const off = client.onChange(() => { clearTimeout(timeout); off(); resolve(); }); });
  expect(streams).toBeGreaterThanOrEqual(2); expect(evaluations).toBeGreaterThanOrEqual(2); expect(await client.getBooleanValue("new-checkout", false)).toBe(true);
});

test("polling refreshes observed flags when streaming is disabled", async () => {
  let value = false;
  const api = await server((_request, response) => { response.writeHead(200, { "Content-Type": "application/json" }); response.end(JSON.stringify(evaluation(value, value ? 2 : 1))); });
  const client = createSwitchyardClient({ apiKey: "key", baseUrl: api.url, cacheTtlMs: 60_000, pollingIntervalMs: 10, streaming: false, logLevel: "silent" }); resources.push(client);
  expect(await client.getBooleanValue("new-checkout", false)).toBe(false); value = true;
  await new Promise((resolve, reject) => { const timeout = setTimeout(() => reject(new Error("Polling refresh timed out")), 1_000); const off = client.onChange(() => { clearTimeout(timeout); off(); resolve(); }); });
  expect(await client.getBooleanValue("new-checkout", false)).toBe(true);
});
