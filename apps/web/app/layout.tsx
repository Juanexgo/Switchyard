import type { Metadata } from "next";
import { headers } from "next/headers";
import "./globals.css";

export async function generateMetadata(): Promise<Metadata> {
  const requestHeaders = await headers();
  const host = requestHeaders.get("x-forwarded-host") ?? requestHeaders.get("host") ?? "localhost:3000";
  const protocol = requestHeaders.get("x-forwarded-proto") ?? (host.startsWith("localhost") ? "http" : "https");
  return {
    metadataBase: new URL(`${protocol}://${host}`),
    title: "Switchyard — Feature flags under your control",
    description: "Feature management for startups and growing teams that want self-hosting, predictable pricing and simple adoption.",
    openGraph: {
      title: "Switchyard — Lanza con control. Paga sin sorpresas.",
      description: "Feature management open-source, self-hosted and built in Latin America.",
      type: "website",
      images: [{ url: "/og.png", width: 1731, height: 909, alt: "Switchyard routes context through feature rules to a controlled release" }],
    },
    twitter: {
      card: "summary_large_image",
      title: "Switchyard — Lanza con control. Paga sin sorpresas.",
      description: "Self-hosted feature management with predictable pricing.",
      images: ["/og.png"],
    },
  };
}

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return <html lang="en"><body>{children}</body></html>;
}
