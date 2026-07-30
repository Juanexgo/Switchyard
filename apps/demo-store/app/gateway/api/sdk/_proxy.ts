const DEFAULT_UPSTREAM = "http://localhost:8080";
const MAX_EVALUATION_BYTES = 32 * 1024;

function problem(status: number, title: string) {
  return Response.json(
    { title },
    { status, headers: { "Cache-Control": "no-store" } },
  );
}

function serverConfiguration() {
  const apiKey = process.env.SWITCHYARD_SDK_KEY?.trim();
  if (!apiKey) return null;
  return {
    apiKey,
    upstream: (process.env.SWITCHYARD_API_URL ?? DEFAULT_UPSTREAM).replace(/\/$/, ""),
  };
}

export async function proxyEvaluation(request: Request) {
  const configuration = serverConfiguration();
  if (!configuration) return problem(503, "The live evaluation gateway is not configured.");

  const contentType = request.headers.get("content-type") ?? "";
  if (!contentType.toLowerCase().startsWith("application/json")) {
    return problem(415, "Evaluation requests must use application/json.");
  }

  const declaredLength = Number(request.headers.get("content-length") ?? 0);
  if (Number.isFinite(declaredLength) && declaredLength > MAX_EVALUATION_BYTES) {
    return problem(413, "The evaluation request is too large.");
  }

  const body = await request.arrayBuffer();
  if (body.byteLength > MAX_EVALUATION_BYTES) {
    return problem(413, "The evaluation request is too large.");
  }

  try {
    const upstream = await fetch(`${configuration.upstream}/api/sdk/evaluate`, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "X-Switchyard-Key": configuration.apiKey,
      },
      body,
      cache: "no-store",
      signal: request.signal,
    });
    return new Response(upstream.body, {
      status: upstream.status,
      headers: {
        "Cache-Control": "no-store",
        "Content-Type": upstream.headers.get("content-type") ?? "application/problem+json",
        "X-Switchyard-Cache": upstream.headers.get("x-switchyard-cache") ?? "unknown",
      },
    });
  } catch {
    return problem(502, "The evaluation service is temporarily unavailable.");
  }
}

export async function proxyStream(request: Request) {
  const configuration = serverConfiguration();
  if (!configuration) return problem(503, "The live evaluation gateway is not configured.");

  try {
    const upstream = await fetch(`${configuration.upstream}/api/sdk/stream`, {
      headers: {
        Accept: "text/event-stream",
        "X-Switchyard-Key": configuration.apiKey,
      },
      cache: "no-store",
      signal: request.signal,
    });
    return new Response(upstream.body, {
      status: upstream.status,
      headers: {
        "Cache-Control": "no-cache, no-store, no-transform",
        "Content-Type": upstream.headers.get("content-type") ?? "text/event-stream",
        "X-Accel-Buffering": "no",
      },
    });
  } catch {
    return problem(502, "The configuration stream is temporarily unavailable.");
  }
}
