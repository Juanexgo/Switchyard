import { afterEach, expect, test } from "vitest";
import { ErrorCode, OpenFeature, ProviderEvents, StandardResolutionReasons } from "@openfeature/server-sdk";
import { SwitchyardOpenFeatureProvider } from "../dist/index.js";

class ContractClient {
  state = "connecting";
  context = {};
  closed = false;
  changes = new Set();
  states = new Set();

  async initialize() { this.emitState("connected"); }
  close() { this.closed = true; this.emitState("closed"); }
  setContext(context) { this.context = context; }
  onChange(listener) { this.changes.add(listener); return () => this.changes.delete(listener); }
  onStateChange(listener) { this.states.add(listener); listener(this.state); return () => this.states.delete(listener); }
  emitChange() { for (const listener of this.changes) listener(); }
  emitState(state) { this.state = state; for (const listener of this.states) listener(state); }
  async getBooleanValue(flagKey, fallback, context) { return (await this.getDetails(flagKey, fallback, context)).value; }

  async getDetails(flagKey, fallback, context) {
    this.lastContext = context;
    if (flagKey === "outage") return { flagKey, value: fallback, variant: "fallback", reason: "ERROR", version: 0, source: "fallback" };
    const values = { boolean: true, string: "ranked", number: 12.5, object: { layout: "compact" } };
    const reasons = { disabled: "FLAG_DISABLED", split: "PERCENTAGE_ROLLOUT", targeted: "TARGETING_MATCH" };
    return {
      flagKey,
      value: values[flagKey] ?? fallback,
      variant: flagKey,
      reason: reasons[flagKey] ?? "DEFAULT",
      version: 9,
      source: flagKey === "cached" ? "cache" : "server",
    };
  }
}

afterEach(async () => {
  await OpenFeature.clearProviders();
  OpenFeature.clearHandlers();
  OpenFeature.setContext({});
});

test("satisfies the applicable OpenFeature Provider 0.8.0 shape and typed resolution contract", async () => {
  const transport = new ContractClient();
  const provider = new SwitchyardOpenFeatureProvider(transport);
  expect(provider.metadata.name).toBe("Switchyard OpenFeature Provider for Node.js");
  expect(provider.runsOn).toBe("server");

  OpenFeature.setContext({ plan: "pro" });
  await OpenFeature.setProviderAndWait(provider);
  const client = OpenFeature.getClient();
  expect(await client.getBooleanValue("boolean", false, { targetingKey: "of-user" })).toBe(true);
  expect(transport.lastContext.targetingKey).toBe("of-user");
  expect(await client.getStringValue("string", "popular")).toBe("ranked");
  expect(await client.getNumberValue("number", 0)).toBe(12.5);
  expect(await client.getObjectValue("object", {})).toEqual({ layout: "compact" });
  expect(transport.context).toEqual({ plan: "pro" });
});

test("maps Switchyard details to standard reasons, metadata and idiomatic errors", async () => {
  const provider = new SwitchyardOpenFeatureProvider(new ContractClient());
  await OpenFeature.setProviderAndWait(provider);
  const client = OpenFeature.getClient();

  expect((await client.getBooleanDetails("disabled", false)).reason).toBe(StandardResolutionReasons.DISABLED);
  expect((await client.getBooleanDetails("split", false)).reason).toBe(StandardResolutionReasons.SPLIT);
  expect((await client.getBooleanDetails("targeted", false)).reason).toBe(StandardResolutionReasons.TARGETING_MATCH);
  const cached = await client.getBooleanDetails("cached", false);
  expect(cached.reason).toBe(StandardResolutionReasons.CACHED);
  expect(cached.flagMetadata).toEqual({ switchyardVersion: 9, source: "cache" });
  const outage = await client.getBooleanDetails("outage", false);
  expect(outage.value).toBe(false);
  expect(outage.reason).toBe(StandardResolutionReasons.ERROR);
  expect(outage.errorCode).toBe(ErrorCode.GENERAL);
  expect(outage.errorMessage).toMatch(/default was returned/);
});

test("emits configuration, stale, error and recovery events and shuts down idempotently", async () => {
  const transport = new ContractClient();
  const provider = new SwitchyardOpenFeatureProvider(transport);
  const observed = [];
  for (const event of [ProviderEvents.ConfigurationChanged, ProviderEvents.Stale, ProviderEvents.Error, ProviderEvents.Ready]) {
    provider.events.addHandler(event, () => observed.push(event));
  }

  await provider.initialize({ targetingKey: "initial-user" });
  transport.emitChange();
  transport.emitState("degraded");
  transport.emitState("offline");
  transport.emitState("connected");
  expect(observed).toEqual([
    ProviderEvents.ConfigurationChanged,
    ProviderEvents.Stale,
    ProviderEvents.Error,
    ProviderEvents.Ready,
  ]);
  expect(transport.context).toEqual({ targetingKey: "initial-user" });
  await provider.onClose();
  await provider.onClose();
  expect(transport.changes.size).toBe(0);
  expect(transport.states.size).toBe(0);
  expect(transport.closed).toBe(false);
});
