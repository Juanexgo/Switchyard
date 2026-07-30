"use client";

import { createContext, createElement, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import type { ConnectionState, EvaluationContext, EvaluationDetails, SwitchyardClient } from "@switchyard/node";

type ProviderState = { client: SwitchyardClient; context: EvaluationContext; connectionState: ConnectionState };
const Context = createContext<ProviderState | null>(null);

export interface SwitchyardProviderProps {
  client: SwitchyardClient;
  context?: EvaluationContext;
  children: ReactNode;
}

export function SwitchyardProvider({ client, context = {}, children }: SwitchyardProviderProps) {
  const [connectionState, setConnectionState] = useState<ConnectionState>(client.state);
  const contextKey = JSON.stringify(context);
  useEffect(() => { client.setContext(context); }, [client, contextKey]);
  useEffect(() => {
    const unsubscribe = client.onStateChange(setConnectionState);
    void client.initialize();
    return unsubscribe;
  }, [client]);
  const value = useMemo(() => ({ client, context, connectionState }), [client, contextKey, connectionState]);
  return createElement(Context.Provider, { value }, children);
}

export interface FlagHookResult<T> {
  value: T;
  isLoading: boolean;
  error: Error | null;
  details: EvaluationDetails<T> | null;
}

export function useSwitchyard(): ProviderState {
  const value = useContext(Context);
  if (!value) throw new Error("Switchyard hooks must be used inside SwitchyardProvider.");
  return value;
}

export function useFeatureFlag<T>(flagKey: string, fallback: T, context?: EvaluationContext): FlagHookResult<T> {
  const { client, context: providerContext } = useSwitchyard();
  const [result, setResult] = useState<FlagHookResult<T>>({ value: fallback, isLoading: true, error: null, details: null });
  const effectiveContext = useMemo(() => ({ ...providerContext, ...(context ?? {}) }), [providerContext, context]);
  const contextKey = JSON.stringify(effectiveContext);
  const evaluate = useCallback(async () => {
    try {
      const details = await client.getDetails(flagKey, fallback, effectiveContext);
      setResult({ value: details.value, isLoading: false, error: null, details });
    } catch (error) {
      setResult({ value: fallback, isLoading: false, error: error instanceof Error ? error : new Error(String(error)), details: null });
    }
  }, [client, flagKey, fallback, contextKey]);
  useEffect(() => { void evaluate(); return client.onChange(() => void evaluate()); }, [client, evaluate]);
  return result;
}

export function useBooleanFlag(flagKey: string, fallback: boolean, context?: EvaluationContext): FlagHookResult<boolean> {
  return useFeatureFlag(flagKey, fallback, context);
}

export type { ConnectionState, EvaluationContext, SwitchyardClient } from "@switchyard/node";
