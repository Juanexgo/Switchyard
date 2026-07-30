export type EvaluationContext = {
  targetingKey?: string;
  email?: string;
  country?: string;
  plan?: string;
  appVersion?: string;
  custom?: Record<string, unknown>;
  [attribute: string]: unknown;
};

export type ConnectionState = "connecting" | "connected" | "degraded" | "offline" | "closed";
export type LogLevel = "silent" | "error" | "warn" | "info" | "debug";
export interface SwitchyardLogger {
  error(message: string, details?: unknown): void;
  warn(message: string, details?: unknown): void;
  info(message: string, details?: unknown): void;
  debug(message: string, details?: unknown): void;
}
export interface SwitchyardClientOptions {
  apiKey: string;
  baseUrl: string;
  timeoutMs?: number;
  maxRetries?: number;
  retryDelayMs?: number;
  pollingIntervalMs?: number;
  streamReconnectDelayMs?: number;
  cacheTtlMs?: number;
  logLevel?: LogLevel;
  logger?: SwitchyardLogger;
  fetch?: typeof globalThis.fetch;
  context?: EvaluationContext;
  streaming?: boolean;
}
export interface EvaluationDetails<T> {
  flagKey: string;
  value: T;
  variant: string;
  reason: string;
  version: number;
  source: "server" | "cache" | "fallback";
}

type ServerEvaluation = Omit<EvaluationDetails<unknown>, "source">;
type Observed = { flagKey: string; fallback: unknown; context: EvaluationContext };
type Listener = () => void;
const levels: Record<LogLevel, number> = { silent: 0, error: 1, warn: 2, info: 3, debug: 4 };

export class SwitchyardClient {
  private readonly options: SwitchyardClientOptions & Required<Pick<SwitchyardClientOptions, "timeoutMs" | "maxRetries" | "retryDelayMs" | "pollingIntervalMs" | "streamReconnectDelayMs" | "cacheTtlMs" | "streaming">>;
  private readonly fetcher: typeof globalThis.fetch;
  private readonly cache = new Map<string, EvaluationDetails<unknown> & { fetchedAt: number }>();
  private readonly observed = new Map<string, Observed>();
  private readonly changeListeners = new Set<Listener>();
  private readonly stateListeners = new Set<(state: ConnectionState) => void>();
  private pollingTimer?: ReturnType<typeof setInterval>;
  private streamAbort?: AbortController;
  private closed = false;
  private started = false;
  private defaultContext: EvaluationContext;
  private connectionState: ConnectionState = "connecting";

  constructor(options: SwitchyardClientOptions) {
    if (!options.apiKey.trim()) throw new Error("Switchyard apiKey is required.");
    if (!options.baseUrl.trim()) throw new Error("Switchyard baseUrl is required.");
    this.options = { ...options, baseUrl: options.baseUrl.replace(/\/$/, ""), timeoutMs: options.timeoutMs ?? 2_000, maxRetries: options.maxRetries ?? 2, retryDelayMs: options.retryDelayMs ?? 100, pollingIntervalMs: options.pollingIntervalMs ?? 30_000, streamReconnectDelayMs: options.streamReconnectDelayMs ?? 1_000, cacheTtlMs: options.cacheTtlMs ?? 30_000, streaming: options.streaming ?? true };
    this.fetcher = options.fetch ?? globalThis.fetch?.bind(globalThis);
    if (!this.fetcher) throw new Error("A Fetch API implementation is required.");
    this.defaultContext = options.context ?? {};
  }

  get state(): ConnectionState { return this.connectionState; }
  async initialize(): Promise<void> {
    if (this.started || this.closed) return;
    this.started = true;
    if (this.options.pollingIntervalMs > 0) this.pollingTimer = setInterval(() => void this.refreshObserved(), this.options.pollingIntervalMs);
    if (this.options.streaming) void this.streamLoop();
  }
  setContext(context: EvaluationContext): void { this.defaultContext = { ...context }; }
  onChange(listener: Listener): () => void { this.changeListeners.add(listener); return () => this.changeListeners.delete(listener); }
  onStateChange(listener: (state: ConnectionState) => void): () => void { this.stateListeners.add(listener); listener(this.connectionState); return () => this.stateListeners.delete(listener); }
  async getBooleanValue(flagKey: string, fallback: boolean, context?: EvaluationContext): Promise<boolean> { return (await this.evaluate(flagKey, fallback, context, "boolean")).value; }
  async getStringValue(flagKey: string, fallback: string, context?: EvaluationContext): Promise<string> { return (await this.evaluate(flagKey, fallback, context, "string")).value; }
  async getNumberValue(flagKey: string, fallback: number, context?: EvaluationContext): Promise<number> { return (await this.evaluate(flagKey, fallback, context, "number")).value; }
  async getJsonValue<T extends object>(flagKey: string, fallback: T, context?: EvaluationContext): Promise<T> { return (await this.evaluate(flagKey, fallback, context, "object")).value; }
  async getDetails<T>(flagKey: string, fallback: T, context?: EvaluationContext): Promise<EvaluationDetails<T>> { return this.evaluate(flagKey, fallback, context, typeof fallback); }
  close(): void { this.closed = true; if (this.pollingTimer) clearInterval(this.pollingTimer); this.streamAbort?.abort(); this.setState("closed"); }

  private async evaluate<T>(flagKey: string, fallback: T, context: EvaluationContext | undefined, expectedType: string): Promise<EvaluationDetails<T>> {
    if (this.closed) return this.fallbackDetails(flagKey, fallback);
    await this.initialize();
    const mergedContext = { ...this.defaultContext, ...(context ?? {}) };
    const cacheKey = stableKey(flagKey, mergedContext);
    this.observed.set(cacheKey, { flagKey, fallback, context: mergedContext });
    const cached = this.cache.get(cacheKey);
    if (cached && Date.now() - cached.fetchedAt < this.options.cacheTtlMs && typeof cached.value === expectedType) return { ...cached, source: "cache" } as EvaluationDetails<T>;
    try { return await this.fetchEvaluation(flagKey, mergedContext, expectedType, cacheKey); }
    catch (error) {
      this.log("warn", `Evaluation failed for ${flagKey}; using a safe local value.`, error);
      this.setState(cached ? "degraded" : "offline");
      if (cached && typeof cached.value === expectedType) return { ...cached, source: "cache" } as EvaluationDetails<T>;
      return this.fallbackDetails(flagKey, fallback);
    }
  }

  private async fetchEvaluation<T>(flagKey: string, context: EvaluationContext, expectedType: string, cacheKey: string): Promise<EvaluationDetails<T>> {
    let lastError: unknown;
    for (let attempt = 0; attempt <= this.options.maxRetries; attempt++) {
      const controller = new AbortController();
      const timeout = setTimeout(() => controller.abort(new Error("Switchyard evaluation timed out.")), this.options.timeoutMs);
      try {
        const response = await this.fetcher(`${this.options.baseUrl}/api/sdk/evaluate`, { method: "POST", headers: { "Content-Type": "application/json", "X-Switchyard-Key": this.options.apiKey }, body: JSON.stringify({ flagKey, context }), signal: controller.signal });
        if (!response.ok) throw new Error(`Switchyard evaluation returned HTTP ${response.status}.`);
        const result = await response.json() as ServerEvaluation;
        if (typeof result.value !== expectedType) throw new Error(`Flag ${flagKey} returned ${typeof result.value}, expected ${expectedType}.`);
        const details = { ...result, value: result.value as T, source: "server" as const };
        const previous = this.cache.get(cacheKey);
        this.cache.set(cacheKey, { ...details, fetchedAt: Date.now() });
        this.setState("connected");
        if (previous && (previous.version !== details.version || !deepEqual(previous.value, details.value))) this.emitChange();
        return details;
      } catch (error) { lastError = error; if (attempt < this.options.maxRetries) await delay(this.options.retryDelayMs * (attempt + 1)); }
      finally { clearTimeout(timeout); }
    }
    throw lastError;
  }

  private async refreshObserved(): Promise<void> {
    await Promise.all([...this.observed.entries()].map(async ([cacheKey, item]) => {
      try { await this.fetchEvaluation(item.flagKey, item.context, typeof item.fallback, cacheKey); }
      catch (error) { this.log("debug", `Background refresh failed for ${item.flagKey}.`, error); this.setState("degraded"); }
    }));
  }

  private async streamLoop(): Promise<void> {
    while (!this.closed) {
      const controller = new AbortController(); this.streamAbort = controller;
      try {
        const response = await this.fetcher(`${this.options.baseUrl}/api/sdk/stream`, { headers: { Accept: "text/event-stream", "X-Switchyard-Key": this.options.apiKey }, signal: controller.signal });
        if (!response.ok || !response.body) throw new Error(`Switchyard stream returned HTTP ${response.status}.`);
        this.setState("connected");
        const reader = response.body.getReader(); const decoder = new TextDecoder(); let buffer = "";
        while (!this.closed) {
          const chunk = await reader.read(); if (chunk.done) break;
          buffer += decoder.decode(chunk.value, { stream: true });
          const frames = buffer.split("\n\n"); buffer = frames.pop() ?? "";
          for (const frame of frames) if (frame.includes("event: configuration")) await this.refreshObserved();
        }
        if (!this.closed) throw new Error("Switchyard stream ended.");
      } catch (error) { if (!this.closed) { this.setState("degraded"); this.log("debug", "Switchyard stream disconnected; reconnecting.", error); await delay(this.options.streamReconnectDelayMs); } }
    }
  }

  private fallbackDetails<T>(flagKey: string, fallback: T): EvaluationDetails<T> { return { flagKey, value: fallback, variant: "fallback", reason: "ERROR", version: 0, source: "fallback" }; }
  private setState(state: ConnectionState): void { if (this.connectionState === state) return; this.connectionState = state; for (const listener of this.stateListeners) listener(state); }
  private emitChange(): void { for (const listener of this.changeListeners) listener(); }
  private log(level: Exclude<LogLevel, "silent">, message: string, details?: unknown): void { if (levels[this.options.logLevel ?? "warn"] >= levels[level]) (this.options.logger ?? console)[level](message, details); }
}

export function createSwitchyardClient(options: SwitchyardClientOptions): SwitchyardClient { return new SwitchyardClient(options); }
function stableKey(flagKey: string, context: EvaluationContext): string { const sorted = Object.keys(context).sort().reduce<Record<string, unknown>>((value, key) => { value[key] = context[key]; return value; }, {}); return `${flagKey}:${JSON.stringify(sorted)}`; }
function deepEqual(left: unknown, right: unknown): boolean { return JSON.stringify(left) === JSON.stringify(right); }
function delay(ms: number): Promise<void> { return new Promise(resolve => setTimeout(resolve, ms)); }
