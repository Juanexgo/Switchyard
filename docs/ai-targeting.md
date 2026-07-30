# AI targeting copilot

Switchyard uses AI at configuration time, not on the evaluation hot path. An
operator describes an audience in natural language; the API asks a configured
model for a schema-bounded proposal; Switchyard validates it; and the operator
must explicitly load, review and publish the rules.

```mermaid
sequenceDiagram
  actor Operator
  participant Web as Flag editor
  participant API as Switchyard API
  participant Model as Configured AI provider
  participant Engine as Deterministic engine

  Operator->>Web: Describe release audience
  Web->>API: Authenticated, CSRF-protected suggestion request
  API->>API: Verify tenant, role, flag and bounds
  API->>Model: Intent + flag type + capability allowlist
  Model-->>API: Strict structured proposal
  API->>API: Validate attributes, operators, values and limits
  API-->>Web: Proposal marked not applied
  Operator->>Web: Review and load proposal
  Operator->>API: Publish normal immutable flag version
  Engine->>Engine: Evaluate SDK requests without AI
```

## Configuration

Local Ollama is the default development provider:

```env
AI_PROVIDER=ollama
AI_MODEL=qwen3:4b
AI_BASE_URL=http://host.docker.internal:11434
AI_API_KEY=
AI_TIMEOUT_SECONDS=120
```

Install Ollama on the Docker host, then prepare and start the model:

```bash
ollama pull qwen3:4b
ollama serve
docker compose up --build
```

The API calls Ollama's native `/api/chat` endpoint and passes the Switchyard
JSON schema through `format`. `stream` and model reasoning output are disabled
for this bounded configuration task. The 120-second timeout accommodates the
first local model load; subsequent calls are normally warmer.

`AI_BASE_URL=http://host.docker.internal:11434` is the Docker Desktop/Colima
development bridge. The verified macOS setup keeps Ollama on its default
`127.0.0.1` binding; do not broaden that binding to an untrusted network. In
production, run Ollama on a private service address and apply the platform's
network policy and resource limits.

OpenAI remains an optional adapter:

```env
AI_PROVIDER=openai
AI_MODEL=gpt-5.6-luna
AI_BASE_URL=https://api.openai.com/v1
AI_API_KEY=inject-through-a-secret-manager
```

The OpenAI adapter uses the Responses API with strict structured output. The
model is an operator setting rather than a browser choice. Missing credentials
return a visible `503` boundary and do not affect manual targeting or SDK
evaluations. Provider failures and quota errors keep the proposal unapplied.

## Data and security boundary

- Ollama requires no provider credential. Cloud provider keys exist only in the
  API process.
- Ollama prompts and outputs remain on operator-controlled infrastructure;
  installing Ollama may still contact its model registry when pulling a model.
- The request contains the operator's bounded instruction, flag key/type and the
  supported attribute/operator vocabulary.
- Stored contexts, evaluation events, email addresses and custom user profiles
  are not loaded into the request.
- Operators are warned not to paste personal data or secrets.
- Only owner, admin and developer roles may request a proposal; viewer access is
  denied and tenant isolation returns not-found.
- Requests require the existing session and CSRF defenses and use a dedicated
  rate limit.
- An allowlist validator rejects unknown attributes/operators, wrong flag value
  types, excessive conditions/rules and invalid percentages.
- Audit evidence stores provider, model and rule count, not prompt content.

## Limitations

The copilot is not an autonomous rollout system, experimentation optimizer or
runtime decision engine. It does not read analytics, customer records or source
code, and it cannot publish. Quality depends on the configured model and the
clarity of the instruction, so human review remains mandatory. Local inference
also consumes host memory and can be slower on the first call.
