const baseUrl = process.env.SWITCHYARD_URL ?? "http://localhost:8080";
const email = process.env.DEMO_EMAIL ?? "demo@example.test";
const password = process.env.DEMO_PASSWORD ?? "demo-switchyard-2026";
const sdkKey = process.env.DEMO_SDK_KEY ?? "sy_sdk_demo00000001_local-development-demo-key-change-me";
const cookies = new Map();

function captureCookies(response) {
  const values = response.headers.getSetCookie?.() ?? [];
  for (const value of values) {
    const [pair] = value.split(";", 1);
    const separator = pair.indexOf("=");
    if (separator > 0) cookies.set(pair.slice(0, separator), pair.slice(separator + 1));
  }
}

function cookieHeader() {
  return [...cookies].map(([name, value]) => `${name}=${value}`).join("; ");
}

async function request(path, options = {}) {
  const headers = new Headers(options.headers);
  if (cookies.size) headers.set("Cookie", cookieHeader());
  if (options.body) headers.set("Content-Type", "application/json");
  if (options.method && !["GET", "HEAD"].includes(options.method)) {
    headers.set("X-CSRF-Token", decodeURIComponent(cookies.get("switchyard.csrf") ?? ""));
  }
  const response = await fetch(`${baseUrl}${path}`, { ...options, headers });
  captureCookies(response);
  if (!response.ok) throw new Error(`${options.method ?? "GET"} ${path} failed (${response.status}): ${await response.text()}`);
  return response.status === 204 ? undefined : response.json();
}

async function waitForEvent(reader, eventName, signal) {
  const decoder = new TextDecoder();
  let buffer = "";
  while (!signal.aborted) {
    const { done, value } = await reader.read();
    if (done) throw new Error("SSE stream closed before configuration propagation.");
    buffer += decoder.decode(value, { stream: true });
    const frames = buffer.split("\n\n");
    buffer = frames.pop() ?? "";
    for (const frame of frames) if (frame.split("\n").includes(`event: ${eventName}`)) return frame;
  }
  throw signal.reason;
}

await request("/api/auth/csrf");
await request("/api/auth/login", { method: "POST", body: JSON.stringify({ email, password }) });
const organizations = await request("/api/organizations");
const organization = organizations.find((item) => item.slug === "switchyard-demo") ?? organizations[0];
if (!organization) throw new Error("No organization is available for the propagation test.");
const projects = await request(`/api/organizations/${organization.id}/projects`);
const project = projects.find((item) => item.key === "demo-store") ?? projects[0];
if (!project) throw new Error("No project is available for the propagation test.");
const flags = await request(`/api/projects/${project.id}/flags`);
const flag = flags.find((item) => item.key === "new-checkout");
if (!flag) throw new Error("The seeded new-checkout flag is unavailable.");
let detail = await request(`/api/flags/${flag.id}`);
let environment = detail.environments.find((item) => item.environment === "development");
if (!environment) throw new Error("The development environment is unavailable.");

const active = await request(`/api/flags/${flag.id}/environments/${environment.environmentId}/rollouts`);
for (const rollout of active.filter((item) => ["scheduled", "running"].includes(item.status))) {
  await request(`/api/rollouts/${rollout.id}/cancel`, { method: "POST", body: JSON.stringify({ expectedRevision: rollout.revision, reason: "Propagation test cleanup" }) });
}

const streamController = new AbortController();
const stream = await fetch(`${baseUrl}/api/sdk/stream`, {
  headers: { Accept: "text/event-stream", "X-Switchyard-Key": sdkKey },
  signal: streamController.signal,
});
if (!stream.ok || !stream.body) throw new Error(`SDK stream failed (${stream.status}).`);
const reader = stream.body.getReader();
await waitForEvent(reader, "ready", streamController.signal);

const targetValue = environment.value !== true;
const startedAt = performance.now();
const created = await request(`/api/flags/${flag.id}/environments/${environment.environmentId}/rollouts`, {
  method: "POST",
  body: JSON.stringify({ mode: "immediate", enabled: true, value: targetValue, expectedVersion: environment.version, reason: "Measure durable Redis propagation" }),
});
const timeoutId = setTimeout(() => streamController.abort(new Error("Configuration propagation exceeded 10 seconds.")), 10_000);
await waitForEvent(reader, "configuration", streamController.signal);
clearTimeout(timeoutId);
const propagationMs = Math.round((performance.now() - startedAt) * 10) / 10;
streamController.abort();

for (let attempt = 0; attempt < 20; attempt++) {
  const rollouts = await request(`/api/flags/${flag.id}/environments/${environment.environmentId}/rollouts`);
  if (rollouts.find((item) => item.id === created.id)?.status === "completed") break;
  await new Promise((resolve) => setTimeout(resolve, 100));
}
detail = await request(`/api/flags/${flag.id}`);
environment = detail.environments.find((item) => item.environment === "development");
if (environment.version !== created.startingVersion + 1 || environment.value !== targetValue) {
  throw new Error("The worker did not persist the immediate rollout result.");
}

console.log(JSON.stringify({ rolloutId: created.id, environmentId: environment.environmentId, version: environment.version, targetValue, propagationMs }, null, 2));
