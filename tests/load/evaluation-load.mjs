import { performance } from "node:perf_hooks";
import { readFileSync } from "node:fs";

function localSetting(name, fallback) {
  if (process.env[name]) return process.env[name];
  try {
    const line = readFileSync(new URL("../../.env", import.meta.url), "utf8").split(/\r?\n/).find(item => item.startsWith(`${name}=`));
    return line ? line.slice(name.length + 1).trim() : fallback;
  } catch {
    return fallback;
  }
}

const baseUrl = process.env.SWITCHYARD_API_URL ?? "http://localhost:8080";
const apiKey = localSetting("DEMO_SDK_KEY", "sy_sdk_demo00000001_local-development-demo-key-change-me");
const requests = Number(process.env.LOAD_REQUESTS ?? 500);
const concurrency = Number(process.env.LOAD_CONCURRENCY ?? 20);
const maximumP95 = Number(process.env.LOAD_MAX_P95_MS ?? 250);

if (!Number.isInteger(requests) || requests < 1 || !Number.isInteger(concurrency) || concurrency < 1) {
  throw new Error("LOAD_REQUESTS and LOAD_CONCURRENCY must be positive integers.");
}

const durations = [];
let next = 0;
let failures = 0;
const statuses = new Map();
const suiteStarted = performance.now();

async function worker() {
  while (true) {
    const index = next++;
    if (index >= requests) return;
    const started = performance.now();
    try {
      const response = await fetch(`${baseUrl}/api/sdk/evaluate`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Switchyard-Key": apiKey },
        body: JSON.stringify({ flagKey: "new-checkout", context: { targetingKey: `load-${index}`, country: "MX", plan: "pro" } }),
      });
      statuses.set(response.status, (statuses.get(response.status) ?? 0) + 1);
      if (!response.ok) failures++;
      else {
        const result = await response.json();
        if (result.flagKey !== "new-checkout" || typeof result.version !== "number") failures++;
      }
    } catch {
      failures++;
    } finally {
      durations.push(performance.now() - started);
    }
  }
}

await Promise.all(Array.from({ length: Math.min(concurrency, requests) }, () => worker()));
durations.sort((a, b) => a - b);
const p95 = durations[Math.ceil(durations.length * 0.95) - 1];
const elapsed = performance.now() - suiteStarted;
const throughput = requests / (elapsed / 1000);
console.log(JSON.stringify({ requests, concurrency, failures, statuses: Object.fromEntries(statuses), p95Ms: Number(p95.toFixed(1)), throughputPerSecond: Number(throughput.toFixed(1)) }));
if (failures > 0) throw new Error(`${failures} evaluations failed.`);
if (p95 > maximumP95) throw new Error(`p95 ${p95.toFixed(1)}ms exceeded ${maximumP95}ms.`);
