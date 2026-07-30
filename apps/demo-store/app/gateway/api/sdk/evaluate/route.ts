import { proxyEvaluation } from "../_proxy";

export const dynamic = "force-dynamic";
export const runtime = "nodejs";

export async function POST(request: Request) {
  return proxyEvaluation(request);
}
