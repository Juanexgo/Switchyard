import { chromium } from "@playwright/test";
import { mkdir, readFile } from "node:fs/promises";

async function localSetting(name, fallback) {
  if (process.env[name]) return process.env[name];
  try {
    const line = (await readFile(".env", "utf8")).split(/\r?\n/).find(item => item.startsWith(`${name}=`));
    return line ? line.slice(name.length + 1).trim() : fallback;
  } catch {
    return fallback;
  }
}

const webUrl = process.env.SWITCHYARD_WEB_URL ?? "http://localhost:3000";
const demoUrl = process.env.SWITCHYARD_DEMO_URL ?? `${webUrl}/demo-store`;
const password = await localSetting("DEMO_PASSWORD", "demo-switchyard-2026");
const output = new URL("../docs/screenshots/", import.meta.url);
await mkdir(output, { recursive: true });

const browser = await chromium.launch();
try {
  const page = await browser.newPage({ viewport: { width: 1440, height: 1000 }, colorScheme: "dark" });
  await page.goto(`${webUrl}/login`);
  await page.getByRole("heading", { name: "Sign in" }).waitFor();
  await page.screenshot({ path: new URL("login.png", output).pathname, fullPage: true, animations: "disabled" });
  await page.getByLabel("Email").fill("demo@example.test");
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  await page.getByRole("link", { name: /Switchyard Demo/ }).click();
  await page.getByRole("link", { name: /Demo Store/ }).click();
  await page.getByRole("link", { name: /New checkout/ }).click();
  await page.getByRole("heading", { name: "New checkout" }).waitFor();
  await page.screenshot({ path: new URL("flag-detail.png", output).pathname, fullPage: true, animations: "disabled" });

  await page.getByRole("link", { name: "Audit log" }).click();
  await page.getByRole("heading", { name: "Audit log & metrics" }).waitFor();
  await page.getByLabel("Operational summary").waitFor();
  await page.screenshot({ path: new URL("audit-metrics.png", output).pathname, fullPage: true, animations: "disabled" });

  await page.getByRole("link", { name: "Team members" }).click();
  await page.getByRole("heading", { name: "Team members" }).waitFor();
  await page.getByPlaceholder("Search members…").waitFor();
  await page.screenshot({ path: new URL("team-members.png", output).pathname, fullPage: true, animations: "disabled" });

  await page.goto(demoUrl);
  await page.getByText("SDK connected").waitFor();
  await page.getByRole("heading", { name: "Express checkout" }).waitFor();
  await page.screenshot({ path: new URL("demo-store.png", output).pathname, fullPage: true, animations: "disabled" });
} finally {
  await browser.close();
}

console.log("Portfolio screenshots captured from the running Switchyard services.");
