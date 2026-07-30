import {
  ErrorCode,
  OpenFeatureEventEmitter,
  ProviderEvents,
  StandardResolutionReasons,
  type EvaluationContext,
  type JsonValue,
  type Provider,
  type ResolutionDetails,
} from "@openfeature/server-sdk";
import { createSwitchyardClient, type EvaluationDetails, type SwitchyardClient, type SwitchyardClientOptions } from "@switchyard/node";

export class SwitchyardOpenFeatureProvider implements Provider {
  readonly metadata = { name: "Switchyard OpenFeature Provider for Node.js" };
  readonly runsOn = "server" as const;
  readonly events = new OpenFeatureEventEmitter();
  private readonly client: SwitchyardClient;
  private readonly ownsClient: boolean;
  private subscriptions: Array<() => void> = [];
  private previousState = "connecting";

  constructor(options: SwitchyardClientOptions | SwitchyardClient) {
    this.ownsClient = !("getBooleanValue" in options);
    this.client = this.ownsClient ? createSwitchyardClient(options as SwitchyardClientOptions) : options as SwitchyardClient;
  }

  async initialize(context?: EvaluationContext): Promise<void> {
    if (context) this.client.setContext(toSwitchyardContext(context));
    this.subscribe();
    await this.client.initialize();
  }
  async onClose(): Promise<void> {
    for (const unsubscribe of this.subscriptions.splice(0)) unsubscribe();
    if (this.ownsClient) this.client.close();
  }

  async resolveBooleanEvaluation(flagKey: string, defaultValue: boolean, context: EvaluationContext): Promise<ResolutionDetails<boolean>> {
    return this.resolve(flagKey, defaultValue, context);
  }
  async resolveStringEvaluation(flagKey: string, defaultValue: string, context: EvaluationContext): Promise<ResolutionDetails<string>> {
    return this.resolve(flagKey, defaultValue, context);
  }
  async resolveNumberEvaluation(flagKey: string, defaultValue: number, context: EvaluationContext): Promise<ResolutionDetails<number>> {
    return this.resolve(flagKey, defaultValue, context);
  }
  async resolveObjectEvaluation<T extends JsonValue>(flagKey: string, defaultValue: T, context: EvaluationContext): Promise<ResolutionDetails<T>> {
    return this.resolve(flagKey, defaultValue, context);
  }

  private async resolve<T>(flagKey: string, defaultValue: T, context: EvaluationContext): Promise<ResolutionDetails<T>> {
    const details = await this.client.getDetails(flagKey, defaultValue, toSwitchyardContext(context));
    return toResolution(details);
  }

  private subscribe(): void {
    if (this.subscriptions.length) return;
    this.subscriptions.push(this.client.onChange(() => {
      this.events.emit(ProviderEvents.ConfigurationChanged, { message: "Switchyard configuration changed." });
    }));
    this.subscriptions.push(this.client.onStateChange(state => {
      const previous = this.previousState;
      this.previousState = state;
      if (state === "degraded") {
        this.events.emit(ProviderEvents.Stale, { message: "Switchyard is serving cached data while reconnecting." });
      } else if (state === "offline") {
        this.events.emit(ProviderEvents.Error, { message: "Switchyard is unavailable; caller defaults are active." });
      } else if (state === "connected" && (previous === "degraded" || previous === "offline")) {
        this.events.emit(ProviderEvents.Ready, { message: "Switchyard connectivity recovered." });
      }
    }));
  }
}

function toSwitchyardContext(context: EvaluationContext): Record<string, unknown> {
  return JSON.parse(JSON.stringify(context)) as Record<string, unknown>;
}

function toResolution<T>(details: EvaluationDetails<T>): ResolutionDetails<T> {
  if (details.source === "fallback") return { value: details.value, variant: details.variant, reason: StandardResolutionReasons.ERROR, errorCode: ErrorCode.GENERAL, errorMessage: "Switchyard was unavailable; the application default was returned." };
  const reason = details.source === "cache" ? StandardResolutionReasons.CACHED : standardReason(details.reason);
  return { value: details.value, variant: details.variant, reason, flagMetadata: { switchyardVersion: details.version, source: details.source } };
}

function standardReason(reason: string): string {
  switch (reason) {
    case "DEFAULT": return StandardResolutionReasons.DEFAULT;
    case "FLAG_DISABLED": return StandardResolutionReasons.DISABLED;
    case "PERCENTAGE_ROLLOUT": return StandardResolutionReasons.SPLIT;
    case "TARGETING_MATCH": return StandardResolutionReasons.TARGETING_MATCH;
    default: return reason || StandardResolutionReasons.UNKNOWN;
  }
}
