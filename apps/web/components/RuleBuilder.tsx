"use client";

import { useState } from "react";
import { TargetingRule } from "./api";

const operators = [
  ["equals", "equals"],
  ["notEquals", "does not equal"],
  ["in", "is one of"],
  ["contains", "contains"],
  ["startsWith", "starts with"],
  ["endsWith", "ends with"],
  ["exists", "exists"],
  ["semverGte", "version ≥"],
  ["before", "is before"],
  ["after", "is after"],
] as const;

type DraftCondition = { attribute: string; operator: string; value: string };
type DraftRule = {
  id: string;
  priority: number;
  name: string;
  match: "all" | "any";
  conditions: DraftCondition[];
  value: string;
  variant: string;
  percentage: string;
};

function valueText(value: unknown) {
  return typeof value === "string" ? value : JSON.stringify(value);
}

function toDraft(rule: TargetingRule, index: number): DraftRule {
  return {
    id: `existing-${index}`,
    priority: rule.priority || (index + 1) * 10,
    name: rule.name || `Rule ${index + 1}`,
    match: rule.match === "any" ? "any" : "all",
    conditions: rule.conditions?.length
      ? rule.conditions.map(condition => ({
          attribute: condition.attribute,
          operator: condition.operator,
          value: Array.isArray(condition.value) ? condition.value.join(", ") : valueText(condition.value),
        }))
      : [{ attribute: "targetingKey", operator: "equals", value: "" }],
    value: valueText(rule.value),
    variant: rule.variant || "targeted",
    percentage: rule.percentage === undefined || rule.percentage === null ? "" : String(rule.percentage),
  };
}

function emptyRule(index: number): DraftRule {
  return {
    id: `new-${Date.now()}-${index}`,
    priority: (index + 1) * 10,
    name: `Rule ${index + 1}`,
    match: "all",
    conditions: [{ attribute: "targetingKey", operator: "equals", value: "" }],
    value: "true",
    variant: "targeted",
    percentage: "",
  };
}

function serializedRules(rules: DraftRule[]) {
  return JSON.stringify(rules.map(rule => ({
    priority: Number(rule.priority),
    name: rule.name,
    match: rule.match,
    conditions: rule.conditions.map(condition => ({
      attribute: condition.attribute,
      operator: condition.operator,
      value: condition.operator === "in"
        ? condition.value.split(",").map(item => item.trim()).filter(Boolean)
        : condition.operator === "exists" ? true : condition.value,
    })),
    value: rule.value,
    variant: rule.variant,
    percentage: rule.percentage === "" ? null : Number(rule.percentage),
  })));
}

export function RuleBuilder({ initialRules, suggestedRules }: {
  initialRules: TargetingRule[];
  suggestedRules?: TargetingRule[];
}) {
  const [rules, setRules] = useState<DraftRule[]>(() => (suggestedRules ?? initialRules).map(toDraft));

  function updateRule(index: number, patch: Partial<DraftRule>) {
    setRules(current => current.map((rule, position) => position === index ? { ...rule, ...patch } : rule));
  }

  function updateCondition(ruleIndex: number, conditionIndex: number, patch: Partial<DraftCondition>) {
    setRules(current => current.map((rule, position) => position === ruleIndex
      ? { ...rule, conditions: rule.conditions.map((condition, nestedPosition) => nestedPosition === conditionIndex ? { ...condition, ...patch } : condition) }
      : rule));
  }

  function addCondition(ruleIndex: number) {
    setRules(current => current.map((rule, position) => position === ruleIndex
      ? { ...rule, conditions: [...rule.conditions, { attribute: "email", operator: "equals", value: "" }] }
      : rule));
  }

  function removeCondition(ruleIndex: number, conditionIndex: number) {
    setRules(current => current.map((rule, position) => position === ruleIndex
      ? { ...rule, conditions: rule.conditions.filter((_, nestedPosition) => nestedPosition !== conditionIndex) }
      : rule));
  }

  return <div className="rule-builder">
    <input type="hidden" name="rules" value={serializedRules(rules)} />
    <div className="rule-builder-heading">
      <div>
        <strong>Targeting rules</strong>
        <p className="muted">Rules run from the lowest priority number to the highest.</p>
      </div>
      <button className="button secondary compact-button" type="button" onClick={() => setRules(current => [...current, emptyRule(current.length)])}>+ Add rule</button>
    </div>

    {rules.length === 0 && <div className="rule-empty">
      <strong>No targeting rules</strong>
      <p className="muted">Every user receives the default value until a rule is added.</p>
    </div>}

    {rules.map((rule, ruleIndex) => <article className="rule-card" key={rule.id}>
      <header>
        <span className="rule-order">{ruleIndex + 1}</span>
        <label>Rule name<input value={rule.name} onChange={event => updateRule(ruleIndex, { name: event.target.value })} required /></label>
        <label className="priority-field">Priority<input type="number" min="1" max="10000" value={rule.priority} onChange={event => updateRule(ruleIndex, { priority: Number(event.target.value) })} required /></label>
        <button className="icon-text-button danger" type="button" onClick={() => setRules(current => current.filter((_, position) => position !== ruleIndex))}>Remove</button>
      </header>

      <div className="rule-logic">
        <span>If</span>
        <select aria-label={`Rule ${ruleIndex + 1} match logic`} value={rule.match} onChange={event => updateRule(ruleIndex, { match: event.target.value as "all" | "any" })}>
          <option value="all">all conditions match (AND)</option>
          <option value="any">any condition matches (OR)</option>
        </select>
      </div>

      <div className="condition-list">
        {rule.conditions.map((condition, conditionIndex) => <div className="condition-row" key={conditionIndex}>
          <span className="condition-join">{conditionIndex === 0 ? "Where" : rule.match === "all" ? "AND" : "OR"}</span>
          <label><span className="sr-only">Attribute</span><input aria-label={`Rule ${ruleIndex + 1} condition ${conditionIndex + 1} attribute`} value={condition.attribute} onChange={event => updateCondition(ruleIndex, conditionIndex, { attribute: event.target.value })} placeholder="email, country, plan…" required /></label>
          <label><span className="sr-only">Operator</span><select aria-label={`Rule ${ruleIndex + 1} condition ${conditionIndex + 1} operator`} value={condition.operator} onChange={event => updateCondition(ruleIndex, conditionIndex, { operator: event.target.value })}>{operators.map(([value, label]) => <option value={value} key={value}>{label}</option>)}</select></label>
          <label><span className="sr-only">Comparison value</span><input aria-label={`Rule ${ruleIndex + 1} condition ${conditionIndex + 1} value`} value={condition.value} onChange={event => updateCondition(ruleIndex, conditionIndex, { value: event.target.value })} disabled={condition.operator === "exists"} placeholder={condition.operator === "in" ? "pro, enterprise" : "Value"} required={condition.operator !== "exists"} /></label>
          <button className="icon-text-button" type="button" disabled={rule.conditions.length === 1} onClick={() => removeCondition(ruleIndex, conditionIndex)} aria-label={`Remove condition ${conditionIndex + 1}`}>×</button>
        </div>)}
      </div>
      <button className="link-button add-condition" type="button" onClick={() => addCondition(ruleIndex)}>+ Add condition</button>

      <footer className="rule-outcome">
        <span>Serve</span>
        <label><span>Value</span><input value={rule.value} onChange={event => updateRule(ruleIndex, { value: event.target.value })} required /></label>
        <label><span>Variant</span><input value={rule.variant} onChange={event => updateRule(ruleIndex, { variant: event.target.value })} required /></label>
        <label><span>Rollout % <small>(optional)</small></span><input type="number" min="0" max="100" step=".01" value={rule.percentage} onChange={event => updateRule(ruleIndex, { percentage: event.target.value })} /></label>
      </footer>
    </article>)}
  </div>;
}
