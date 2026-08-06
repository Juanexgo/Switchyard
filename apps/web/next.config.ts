import type { NextConfig } from "next";

const publicApiOrigin = process.env.NEXT_PUBLIC_API_URL?.replace(/\/$/, "") ?? "";
const internalApiOrigin = process.env.SWITCHYARD_API_INTERNAL_URL?.replace(/\/$/, "") ?? "http://localhost:8080";
const demoStoreOrigin = process.env.DEMO_STORE_INTERNAL_URL ?? "http://demo-store:3001";
const developmentScriptSource = process.env.NODE_ENV === "development" ? " 'unsafe-eval'" : "";
const securityHeaders = [
  { key: "Content-Security-Policy", value: `default-src 'self'; script-src 'self' 'unsafe-inline'${developmentScriptSource}; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'${publicApiOrigin ? ` ${publicApiOrigin}` : ""}; font-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'` },
  { key: "Cross-Origin-Opener-Policy", value: "same-origin" },
  { key: "Permissions-Policy", value: "camera=(), microphone=(), geolocation=(), payment=(), usb=()" },
  { key: "Referrer-Policy", value: "no-referrer" },
  { key: "X-Content-Type-Options", value: "nosniff" },
  { key: "X-Frame-Options", value: "DENY" },
];

const nextConfig: NextConfig = {
  output: "standalone",
  poweredByHeader: false,
  // Local inference is intentionally bounded by the API at 120 seconds. Keep
  // the same-origin reverse proxy alive slightly longer so a cold Ollama model
  // cannot be cut off by Next.js' 30-second default.
  experimental: { proxyTimeout: 130_000 },
  async headers() {
    return [{ source: "/(.*)", headers: securityHeaders }];
  },
  async rewrites() {
    return [
      { source: "/api/:path*", destination: `${internalApiOrigin}/api/:path*` },
      { source: "/demo-store/:path*", destination: `${demoStoreOrigin}/demo-store/:path*` },
    ];
  },
};
export default nextConfig;
