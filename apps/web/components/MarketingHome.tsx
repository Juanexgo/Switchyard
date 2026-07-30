"use client";

import Link from "next/link";
import { useEffect, useState } from "react";

type Language = "es" | "en";

const copy = {
  es: {
    nav: ["Producto", "Despliegue", "Seguridad", "Precios", "Latinoamérica"],
    signIn: "Iniciar sesión",
    eyebrow: "Feature management para equipos en crecimiento",
    titleA: "Describe el cambio.",
    titleB: "Switchyard controla el riesgo.",
    intro: "Una plataforma de feature management para diseñar audiencias con IA, evaluar cada solicitud de forma determinista y lanzar sin volver a desplegar.",
    primary: "Crear cuenta gratis",
    secondary: "Explorar Pro",
    available: "Community gratis · Pro US$49 · Business US$149 por organización",
    railTitle: "Evaluación en producción",
    railCopy: "Una decisión trazable desde el contexto hasta la interfaz.",
    result: "checkout renovado",
    proof: [
      ["Open-source", "Self-hosted desde el primer día"],
      ["IA + reglas", "Diseño asistido, ejecución determinista"],
      ["3 SDKs", "Node, React y Python"],
      ["Incluido", "Auditoría, versiones y rollback"],
    ],
    problemEyebrow: "Menos plataforma. Más entregas.",
    problemTitle: "Lo esencial para operar feature flags sin complejidad enterprise.",
    problemIntro: "No competimos por tener más menús. Switchyard se concentra en las capacidades que reducen riesgo y aceleran adopción.",
    pillars: [
      ["01", "Simplicidad", "Una topología clara, tres ambientes por proyecto y configuración que se entiende sin un equipo de plataforma dedicado."],
      ["02", "Precio", "Modelo por organización o proyecto. Sin convertir cada usuario objetivo en una línea inesperada de la factura."],
      ["03", "Control", "Tus datos, tus ambientes y tu infraestructura. Ejecuta Switchyard localmente o dentro de tu propia nube."],
      ["04", "Adopción", "SDKs pequeños, fallbacks seguros, Docker Compose y compatibilidad OpenFeature para reducir dependencia."],
    ],
    deliveryEyebrow: "El mismo producto, tu modelo operativo",
    deliveryTitle: "Empieza bajo tus términos.",
    deliveryIntro: "La arquitectura ya es desplegable y multi-tenant. La oferta comercial avanza por etapas para no prometer operación que todavía no ha sido ejercitada públicamente.",
    deployment: [
      ["Self-hosted", "Disponible", "Ejecuta el stack completo con Docker Compose. Código, datos y operación permanecen bajo tu control.", "Desplegar localmente"],
      ["Switchyard Cloud", "Acceso anticipado", "Instancia administrada con precio fijo por organización. La operación pública y los SLA están en preparación.", "Unirse al acceso anticipado"],
      ["Tu nube / BYOC", "Design partner", "Despliegue dedicado dentro de la cuenta cloud del cliente, con red, secretos y datos bajo su gobierno.", "Explorar BYOC"],
    ],
    securityEyebrow: "Seguridad de producto + acompañamiento",
    securityTitle: "Reduce riesgo desde la flag hasta la infraestructura.",
    securityIntro: "La base de seguridad forma parte del producto. Para equipos que necesitan apoyo adicional, Switchyard define servicios de adopción y hardening con alcance y disponibilidad explícitos.",
    securityEvidence: [
      ["Aislamiento tenant", "Autorización y consultas calificadas por organización"],
      ["Credenciales protegidas", "Sesiones y API keys almacenadas mediante hash"],
      ["Controles de abuso", "Rate limiting, límites de entrada y configuración fail-closed"],
      ["Trazabilidad", "Auditoría inmutable, versiones, actores y rollback"],
      ["Supply chain", "CodeQL, Dependabot, Gitleaks, SBOM y provenance"],
      ["Operación segura", "Headers, contenedores sin privilegios y runbooks de recuperación"],
    ],
    securityServices: [
      ["01", "Base de seguridad", "Incluido", "Configuración segura, modelo de amenazas, checklist de producción y controles verificables incluidos con Community."],
      ["02", "Pentesting web, API y nube", "Design partner", "Engagement autorizado black-box o gray-box con hallazgos técnicos, reporte ejecutivo, acompañamiento de remediación y retest."],
      ["03", "Adopción y migración", "Acceso anticipado", "Sesión guiada en español para integrar SDKs, OpenFeature, ambientes y una primera política de rollout."],
      ["04", "Hardening de despliegue / BYOC", "Design partner", "Revisión conjunta de TLS, secretos, red privada, observabilidad, backups y límites operativos en la nube del cliente."],
      ["05", "Preparación ante incidentes", "Roadmap", "Taller de runbooks, rotación de credenciales y recuperación. No representa monitoreo SOC ni respuesta 24/7."],
    ],
    securityBoundary: "El pentesting se ofrece como design partner y requiere autorización escrita; no implica certificación de cumplimiento, SOC administrado ni respuesta 24/7.",
    pricingEyebrow: "Precio predecible",
    pricingTitle: "Paga por el espacio que administras, no por cada persona evaluada.",
    pricingIntro: "Tres niveles por organización. Sin cobrar por cada usuario evaluado y sin esconder auditoría o rollback detrás de complementos.",
    plans: [
      ["Community", "US$0", "para siempre", ["Feature flags y rollouts completos", "Node, React, Python y OpenFeature", "Auditoría, versiones y rollback", "IA con tu propia clave de proveedor"], "Comenzar gratis"],
      ["Pro", "US$49", "por organización / mes", ["Todo Community", "Copiloto de targeting con IA", "Onboarding en español o inglés", "Acceso anticipado a operación cloud"], "Elegir Pro"],
      ["Business", "US$149", "por organización / mes", ["Todo Pro", "Security Center y assessments", "Ruta de pentesting autorizada", "Planeación de hardening BYOC"], "Elegir Business"],
    ],
    latamEyebrow: "Diseñado desde Latinoamérica",
    latamTitle: "La infraestructura global también necesita contexto local.",
    latamIntro: "Switchyard prioriza documentación, onboarding y atención en español. Cloud y BYOC se diseñan para equipos que necesitan cercanía, soberanía de datos y contratos fáciles de entender.",
    latamPoints: ["Experiencia comercial en español", "Arquitectura preparada para regiones del cliente", "Precios transparentes en lugar de métricas opacas", "Comunidad open-source antes que dependencia contractual"],
    compareTitle: "Ganar por claridad, no por cantidad.",
    compareRows: [
      ["Implementación inicial", "Un repositorio y Docker Compose", "Programa enterprise y múltiples dependencias"],
      ["Unidad de precio", "Organización, proyecto y capacidad", "Asientos, usuarios objetivo y consumo combinado"],
      ["Control de datos", "Self-hosted o nube del cliente", "Infraestructura principalmente del proveedor"],
      ["Cambios seguros", "Auditoría y rollback incluidos", "Capacidades condicionadas por plan"],
      ["Adopción", "SDKs directos y OpenFeature", "Suite amplia con mayor superficie operativa"],
    ],
    finalEyebrow: "Controla el cambio",
    finalTitle: "Tu siguiente release no necesita otra plataforma complicada.",
    finalCopy: "Prueba el flujo completo localmente: crea una flag, segmenta usuarios, observa evaluaciones y revierte una versión sin volver a desplegar tu aplicación.",
    finalPrimary: "Abrir Switchyard",
    finalSecondary: "Probar demo-store",
    footer: "Feature management simple, predecible y bajo tu control.",
    statusNote: "Los cobros se habilitan únicamente al configurar precios Stripe. IA requiere una clave del proveedor en el servidor; ninguna de las dos credenciales llega al navegador.",
  },
  en: {
    nav: ["Product", "Deployment", "Security", "Pricing", "Latin America"],
    signIn: "Sign in",
    eyebrow: "Feature management for growing teams",
    titleA: "Describe the change.",
    titleB: "Switchyard controls the risk.",
    intro: "A feature-management platform that designs audiences with AI, evaluates every request deterministically and releases without another deployment.",
    primary: "Create a free account",
    secondary: "Explore Pro",
    available: "Free Community · Pro US$49 · Business US$149 per organization",
    railTitle: "Production evaluation",
    railCopy: "One traceable decision from context to interface.",
    result: "new checkout",
    proof: [
      ["Open-source", "Self-hosted from day one"],
      ["AI + rules", "Assisted design, deterministic execution"],
      ["3 SDKs", "Node, React and Python"],
      ["Included", "Audit, versions and rollback"],
    ],
    problemEyebrow: "Less platform. More delivery.",
    problemTitle: "Everything required to operate feature flags without enterprise complexity.",
    problemIntro: "We do not compete on menu count. Switchyard focuses on the capabilities that reduce risk and make adoption faster.",
    pillars: [
      ["01", "Simplicity", "A clear topology, three environments per project and configuration that works without a dedicated platform team."],
      ["02", "Price", "An organization or project model. No turning every targeted user into a surprising invoice line."],
      ["03", "Control", "Your data, environments and infrastructure. Run Switchyard locally or inside your own cloud."],
      ["04", "Adoption", "Small SDKs, safe fallbacks, Docker Compose and OpenFeature compatibility to reduce lock-in."],
    ],
    deliveryEyebrow: "One product, your operating model",
    deliveryTitle: "Start on your terms.",
    deliveryIntro: "The architecture is deployable and multi-tenant today. The commercial offer advances in stages so it never claims public operations that have not been exercised.",
    deployment: [
      ["Self-hosted", "Available", "Run the complete stack with Docker Compose. Code, data and operations stay under your control.", "Deploy locally"],
      ["Switchyard Cloud", "Early access", "A managed instance with a fixed organization price. Public operations and SLAs are in preparation.", "Join early access"],
      ["Your cloud / BYOC", "Design partner", "A dedicated deployment inside the customer cloud account with customer-governed networks, secrets and data.", "Explore BYOC"],
    ],
    securityEyebrow: "Product security + guidance",
    securityTitle: "Reduce risk from the flag to the infrastructure.",
    securityIntro: "The security baseline is part of the product. For teams that need additional help, Switchyard defines adoption and hardening services with explicit scope and availability.",
    securityEvidence: [
      ["Tenant isolation", "Authorization and organization-qualified queries"],
      ["Protected credentials", "Sessions and API keys stored as hashes"],
      ["Abuse controls", "Rate limits, input bounds and fail-closed configuration"],
      ["Traceability", "Immutable audit, versions, actors and rollback"],
      ["Supply chain", "CodeQL, Dependabot, Gitleaks, SBOM and provenance"],
      ["Secure operations", "Headers, unprivileged containers and recovery runbooks"],
    ],
    securityServices: [
      ["01", "Security baseline", "Included", "Secure configuration, threat model, production checklist and verifiable controls included with Community."],
      ["02", "Web, API and cloud pentesting", "Design partner", "Authorized black-box or gray-box engagement with technical findings, executive reporting, remediation guidance and retest."],
      ["03", "Adoption and migration", "Early access", "Spanish-guided session to integrate SDKs, OpenFeature, environments and a first rollout policy."],
      ["04", "Deployment / BYOC hardening", "Design partner", "Joint review of TLS, secrets, private networking, observability, backups and operating limits in the customer cloud."],
      ["05", "Incident readiness", "Roadmap", "Runbook, credential rotation and recovery workshop. This is not SOC monitoring or 24/7 response."],
    ],
    securityBoundary: "Pentesting is offered as a design-partner engagement and requires written authorization; it does not imply compliance certification, managed SOC or 24/7 response.",
    pricingEyebrow: "Predictable pricing",
    pricingTitle: "Pay for the space you manage, not every person you evaluate.",
    pricingIntro: "Three organization plans. No charge for every evaluated user and no hiding audit or rollback behind add-ons.",
    plans: [
      ["Community", "US$0", "forever", ["Complete flags and rollouts", "Node, React, Python and OpenFeature", "Audit, versions and rollback", "AI with your own provider key"], "Start free"],
      ["Pro", "US$49", "per organization / month", ["Everything in Community", "AI targeting copilot", "English or Spanish onboarding", "Early-access cloud operations"], "Choose Pro"],
      ["Business", "US$149", "per organization / month", ["Everything in Pro", "Security Center and assessments", "Authorized pentest pathway", "BYOC hardening planning"], "Choose Business"],
    ],
    latamEyebrow: "Built from Latin America",
    latamTitle: "Global infrastructure still needs local context.",
    latamIntro: "Switchyard prioritizes Spanish documentation, onboarding and assistance. Cloud and BYOC are being designed for teams that need proximity, data sovereignty and understandable contracts.",
    latamPoints: ["Spanish commercial experience", "Architecture ready for customer regions", "Transparent pricing instead of opaque metrics", "Open-source community before contractual dependency"],
    compareTitle: "Win through clarity, not quantity.",
    compareRows: [
      ["Initial implementation", "One repository and Docker Compose", "Enterprise program and multiple dependencies"],
      ["Pricing unit", "Organization, project and capacity", "Seats, targeted users and combined usage"],
      ["Data control", "Self-hosted or customer cloud", "Primarily vendor infrastructure"],
      ["Safe changes", "Audit and rollback included", "Capabilities conditioned by plan"],
      ["Adoption", "Direct SDKs and OpenFeature", "Broad suite with a larger operational surface"],
    ],
    finalEyebrow: "Control change",
    finalTitle: "Your next release does not need another complicated platform.",
    finalCopy: "Try the complete flow locally: create a flag, target users, observe evaluations and restore a version without redeploying your application.",
    finalPrimary: "Open Switchyard",
    finalSecondary: "Try demo-store",
    footer: "Feature management that is simple, predictable and under your control.",
    statusNote: "Charges activate only when Stripe prices are configured. AI requires a server-side provider key; neither credential is exposed to the browser.",
  },
} as const;

export function MarketingHome() {
  const [language, setLanguage] = useState<Language>("es");
  const [releaseIntent, setReleaseIntent] = useState("Activar el checkout nuevo para clientes Pro en México");
  const [previewIndex, setPreviewIndex] = useState(0);
  const text = copy[language];
  const navigationTargets = ["#product", "#deployment", "#security", "#pricing", "#latam"] as const;
  const previews = [
    { context: "user-123 · MX · pro", rule: "country = MX AND plan = pro", result: language === "es" ? "checkout renovado" : "new checkout", detail: "true · v4" },
    { context: "ana@acme.com · enterprise", rule: "email ends with @acme.com", result: language === "es" ? "acceso anticipado" : "early access", detail: "true · v8" },
    { context: "qa-42 · staging · 3.2.1", rule: "appVersion ≥ 3.2.0", result: language === "es" ? "interfaz beta" : "beta interface", detail: "beta · v12" },
  ];
  const preview = previews[previewIndex] ?? previews[0]!;

  useEffect(() => {
    document.documentElement.lang = "es";
  }, []);

  function changeLanguage(next: Language) {
    setLanguage(next);
    document.documentElement.lang = next;
  }

  function evaluateIntent() {
    const normalized = releaseIntent.toLowerCase();
    setPreviewIndex(normalized.includes("correo") || normalized.includes("email") || normalized.includes("enterprise") ? 1
      : normalized.includes("staging") || normalized.includes("qa") || normalized.includes("versión") || normalized.includes("version") ? 2 : 0);
  }

  return <main className="marketing-page">
    <header className="marketing-nav">
      <Link className="marketing-brand" href="/"><span>S</span><strong>Switchyard</strong><small>Feature management</small></Link>
      <nav aria-label={language === "es" ? "Navegación comercial" : "Commercial navigation"}>
        {text.nav.map((label, index) => <a key={label} href={navigationTargets[index] ?? "#product"}>{label}</a>)}
      </nav>
      <div className="marketing-nav-actions">
        <div className="language-switch" role="group" aria-label={language === "es" ? "Idioma" : "Language"}>
          <button className={language === "es" ? "active" : ""} type="button" onClick={() => changeLanguage("es")} aria-pressed={language === "es"}>ES</button>
          <button className={language === "en" ? "active" : ""} type="button" onClick={() => changeLanguage("en")} aria-pressed={language === "en"}>EN</button>
        </div>
        <Link className="marketing-signin" href="/login">{text.signIn} <span aria-hidden="true">→</span></Link>
      </div>
    </header>

    <section className="marketing-hero" aria-labelledby="marketing-title">
      <div className="marketing-hero-copy">
        <p className="marketing-kicker"><span />{text.eyebrow}</p>
        <h1 id="marketing-title">{text.titleA}<br/><em>{text.titleB}</em></h1>
        <p>{text.intro}</p>
        <div className="marketing-prompt">
          <label htmlFor="release-intent">{language === "es" ? "¿Qué quieres lanzar?" : "What do you want to release?"}</label>
          <div><input id="release-intent" value={releaseIntent} onChange={event => setReleaseIntent(event.target.value)} maxLength={180}/><button type="button" onClick={evaluateIntent} aria-label={language === "es" ? "Previsualizar evaluación" : "Preview evaluation"}><span aria-hidden="true">↑</span></button></div>
          <small>{language === "es" ? "La IA diseña la propuesta. Tu equipo revisa. El motor determinista evalúa." : "AI designs the proposal. Your team reviews. The deterministic engine evaluates."}</small>
        </div>
        <div className="marketing-actions"><Link className="marketing-primary" href="/login?mode=register">{text.primary}<span aria-hidden="true">→</span></Link><Link className="marketing-secondary" href="/login?mode=register&plan=pro">{text.secondary}<span aria-hidden="true">→</span></Link></div>
        <small className="availability-note"><i aria-hidden="true"/>{text.available}</small>
      </div>
      <aside className="evaluation-console" aria-label={text.railTitle}>
        <header><span>switchyard / production</span><b>LIVE</b></header>
        <div className="evaluation-copy"><small>{text.railTitle}</small><strong>{text.railCopy}</strong></div>
        <ol>
          <li key={`context-${previewIndex}`}><span>01</span><div><small>CONTEXT</small><strong>{preview.context}</strong></div><code>normalized</code></li>
          <li key={`rule-${previewIndex}`}><span>02</span><div><small>RULE</small><strong>{preview.rule}</strong></div><code>match</code></li>
          <li key={`result-${previewIndex}`}><span>03</span><div><small>RESULT</small><strong>{preview.result}</strong></div><code>{preview.detail}</code></li>
        </ol>
        <footer><span>Propagation</span><strong>625 ms</strong><span>Source</span><strong>SSE + polling</strong></footer>
      </aside>
    </section>

    <section className="marketing-proof" aria-label="Switchyard proof points">
      {text.proof.map(([value, detail]) => <article key={value}><strong>{value}</strong><span>{detail}</span></article>)}
    </section>

    <section className="marketing-section product-positioning" id="product">
      <header className="marketing-section-heading"><div><p className="marketing-kicker">{text.problemEyebrow}</p><h2>{text.problemTitle}</h2></div><p>{text.problemIntro}</p></header>
      <div className="position-grid">{text.pillars.map(([number, title, detail]) => <article key={number}><span>{number}</span><h3>{title}</h3><p>{detail}</p></article>)}</div>
    </section>

    <section className="deployment-section" id="deployment">
      <div className="deployment-intro"><p className="marketing-kicker">{text.deliveryEyebrow}</p><h2>{text.deliveryTitle}</h2><p>{text.deliveryIntro}</p><pre><code>docker compose up --build</code><span>↵</span></pre></div>
      <div className="deployment-list">{text.deployment.map(([title, status, detail, action], index) => <article key={title} className={index === 0 ? "available" : ""}><header><span>0{index + 1}</span><b>{status}</b></header><h3>{title}</h3><p>{detail}</p><a href={index === 0 ? "#pricing" : "#status-note"}>{action}<span aria-hidden="true">→</span></a></article>)}</div>
    </section>

    <section className="security-section" id="security" aria-labelledby="security-title">
      <header className="security-heading">
        <div><p className="marketing-kicker">{text.securityEyebrow}</p><h2 id="security-title">{text.securityTitle}</h2></div>
        <p>{text.securityIntro}</p>
      </header>
      <div className="security-evidence" aria-label={language === "es" ? "Controles incluidos" : "Included controls"}>
        {text.securityEvidence.map(([title, detail], index) => <article key={title}><span>0{index + 1}</span><div><h3>{title}</h3><p>{detail}</p></div></article>)}
      </div>
      <div className="security-services">
        {text.securityServices.map(([number, title, status, detail]) => <article key={number}><span>{number}</span><div><h3>{title}</h3><p>{detail}</p></div><b>{status}</b></article>)}
      </div>
      <p className="security-boundary"><span aria-hidden="true">!</span>{text.securityBoundary}</p>
    </section>

    <section className="marketing-section pricing-section" id="pricing">
      <header className="marketing-section-heading"><div><p className="marketing-kicker">{text.pricingEyebrow}</p><h2>{text.pricingTitle}</h2></div><p>{text.pricingIntro}</p></header>
      <div className="pricing-grid">{text.plans.map(([name, price, unit, features, action], index) => <article key={name} className={index === 1 ? "featured" : ""}><div className="plan-index">0{index + 1}</div><h3>{name}</h3><strong>{price}</strong><small>{unit}</small><ul>{features.map(feature => <li key={feature}><span aria-hidden="true">✓</span>{feature}</li>)}</ul><a href={index === 0 ? "/login?mode=register" : index === 1 ? "/login?mode=register&plan=pro" : "/login?mode=register&plan=business"}>{action}<span aria-hidden="true">→</span></a></article>)}</div>
      <p className="status-note" id="status-note">{text.statusNote}</p>
    </section>

    <section className="latam-section" id="latam">
      <div><p className="marketing-kicker">{text.latamEyebrow}</p><h2>{text.latamTitle}</h2><p>{text.latamIntro}</p></div>
      <ul>{text.latamPoints.map((point, index) => <li key={point}><span>0{index + 1}</span>{point}</li>)}</ul>
    </section>

    <section className="comparison-section" aria-labelledby="comparison-title">
      <header><p className="marketing-kicker">Switchyard point of view</p><h2 id="comparison-title">{text.compareTitle}</h2></header>
      <div className="comparison-table" role="table" aria-label={text.compareTitle}>
        <div className="comparison-row comparison-head" role="row"><span role="columnheader">Decision</span><strong role="columnheader">Switchyard</strong><span role="columnheader">Enterprise suite</span></div>
        {text.compareRows.map(([decision, switchyard, enterprise]) => <div className="comparison-row" role="row" key={decision}><span role="cell">{decision}</span><strong role="cell">{switchyard}</strong><span role="cell">{enterprise}</span></div>)}
      </div>
    </section>

    <section className="marketing-final">
      <div><p className="marketing-kicker">{text.finalEyebrow}</p><h2>{text.finalTitle}</h2><p>{text.finalCopy}</p></div>
      <div className="marketing-actions"><Link className="marketing-primary" href="/login">{text.finalPrimary}<span aria-hidden="true">→</span></Link><Link className="marketing-secondary" href="/demo-store">{text.finalSecondary}<span aria-hidden="true">→</span></Link></div>
    </section>

    <footer className="marketing-footer"><Link className="marketing-brand" href="/"><span>S</span><strong>Switchyard</strong><small>Feature management</small></Link><p>{text.footer}</p><div><span>Open-source</span><span>OpenFeature</span><span>Built in LATAM</span></div></footer>
  </main>;
}
