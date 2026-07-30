import type { Metadata } from "next";
import { headers } from "next/headers";
import "./globals.css";

export async function generateMetadata(): Promise<Metadata> {
  const requestHeaders = await headers();
  const host = requestHeaders.get("x-forwarded-host") ?? requestHeaders.get("host") ?? "localhost:3000";
  const protocol = requestHeaders.get("x-forwarded-proto") ?? (host.startsWith("localhost") ? "http" : "https");
  const metadataBase = new URL(`${protocol}://${host}`);
  return {
    metadataBase,
    title: "Switchyard Live Store",
    description: "A live commerce demonstration of Switchyard targeting, reactive configuration and safe SDK delivery.",
    openGraph: {
      title: "Switchyard Live Store",
      description: "The storefront that changes without a release.",
      type: "website",
      images: [{ url: "/demo-store/og.png", width: 1731, height: 909, alt: "Switchyard Live Store feature-delivery routing" }],
    },
    twitter: {
      card: "summary_large_image",
      title: "Switchyard Live Store",
      description: "The storefront that changes without a release.",
      images: ["/demo-store/og.png"],
    },
  };
}

export default function Layout({children}:{children:React.ReactNode}) { return <html lang="en"><body>{children}</body></html>; }
