# Design system and Stitch traceability

## Source

- Stitch project: **Switchyard Feature Management Platform**
- Project ID: `10179485704176447231`
- Phase 0 input: attached combined HTML/code export (3,127 lines)
- Direct MCP status: unavailable in the active Codex toolset on 2026-07-17; a
  request to `https://stitch.googleapis.com/mcp` returned HTTP `405` and did not
  expose authenticated project resources.

The export is reference material. Future implementation must preserve product
hierarchy and visual intent while replacing static data and CDN scripts with
accessible components, application routes, and real API states.

## Screen inventory

| Product area | Stitch screen ID | Planned route / artifact | Phase |
|---|---|---|---:|
| Audit Log & Metrics | `112a1d2c7c254659bcaecd8609e1c835` | `/orgs/[org]/projects/[project]/activity` | 2, 6 |
| Team Members | `e771485d709e43ff996eb71c72ae2c2f` | `/orgs/[org]/settings/members` | 1 |
| Domain model | `48f54df6b1904906937b74bb21c29941` | `docs/domain-model.md` | 0 |
| Progress | `6ff43f6a109a46d3a61ff6f9619e8288` | `docs/progress.md` | all |
| Feature Flag Inventory | `b1e8531acbb241b492436f93b291dc9c` | `/orgs/[org]/projects/[project]/flags` | 2 |
| API Keys Management | `e0f213ebfada488aa80c5f6969e5e2a1` | `/orgs/[org]/projects/[project]/api-keys` | 2 |
| Flag Detail & Rules Editor | `4453ce975ab64459833836369f5e5b1c` | `/orgs/[org]/projects/[project]/flags/[flag]` | 2, 3 |
| Organization Selector | `35a89705c41741c79d67ec8af3e74056` | `/organizations` | 1 |
| Design System | `asset-stub-assets_b85871b0c16546669c633bdec15a4d18` | this document + web tokens | 0, 1 |
| Projects & Environments | `efd9d33323c54bba88a3f420ab662482` | `/orgs/[org]/projects/[project]/environments` | 2 |
| Architecture | `d4587a65297e43848914e6e04ea6c232` | `docs/architecture.md` | 0 |
| Switchyard Logo | `07b62fef70c842ac90fa9867aaa06ad7` | shared brand asset | 1 |
| Login & Onboarding | `5b0dae2c4581433eae4781836eedcba8` | `/login`, `/onboarding` | 1 |
| Implementation plan | `5547498b8b1c4007992f05e170893f05` | `docs/implementation-plan.md` | 0 |

Routes are proposed information architecture, not implemented deep links.

## Visual language

### Typography

- Inter is the interface family; JetBrains Mono is reserved for keys, hashes,
  versions, code, and machine identifiers.
- Exported hierarchy: 32/40 bold desktop page title, 24/32 mobile title, 24/32
  section title, 18/28 subsection, 16/24 large body, 14/20 body, 13/18 supporting
  copy, and 12/16 uppercase label.
- Uppercase labels are for compact navigation/status metadata, not paragraphs.

### Color roles

Phase 1 must encode semantic roles as CSS custom properties consumed by Tailwind:

| Role | Light reference | Use |
|---|---|---|
| canvas | `#fcf8fa` / `#f8fafc` | application background |
| surface | `#ffffff` | tables, dialogs, controls |
| low surface | `#f6f3f5` | grouped regions and hover |
| border | `#c6c6cd` | dividers and control outlines |
| text | `#1b1b1d` | primary content |
| muted text | `#45464d` | secondary content |
| action | `#4648d4` | primary actions and active state |
| development | `#94a3b8` | environment identity |
| staging/warning | `#f59e0b` | environment and caution |
| production | `#6366f1` | environment identity |
| success | `#10b981` | healthy/enabled |
| error | `#ef4444` / `#ba1a1a` | destructive/error |

Final values must pass WCAG contrast checks in both themes; visual references are
not acceptance evidence by themselves.

### Shape, spacing, and density

- Base spacing unit: 4px; common stacks: 4, 8, 16, and 24px.
- Desktop page margin: 32px; content cap: 1440px.
- Corners remain restrained at roughly 2–8px. Pills are reserved for status/tags.
- Prefer dividers and whitespace over nested cards. Metrics may use a 12-column
  bento grid when comparison benefits from it.
- Tables represent flags, members, invitations, and keys; narrow layouts transform
  rows into labelled groups where action density permits.

## Application shell

Desktop uses a fixed 64px top bar, project/context side navigation, and a fluid
main canvas. Mobile collapses global and local navigation into labelled controls.
Search, context selectors, command palette, theme, help, and account actions remain
keyboard reachable.

Navigation state comes from the route. Every resource view has a stable deep link.
Breadcrumbs appear on nested flag and environment views. Context changes preserve
a safe equivalent destination or return to that context's overview.

## Shared component inventory

- App shell, global navigation, context switcher, breadcrumbs, command palette.
- Button, icon button, link, input, combobox, checkbox/switch, and textarea.
- Dialog/alert dialog, drawer, menu, tooltip, toast, inline error, empty state.
- Data table with sorting, filters, pagination, row actions, and responsive mode.
- Environment/status badges, tag, masked secret, copy/reveal action.
- Timeline, structured diff, metric tile, time-series chart, and skeleton.
- Rule builder with explicit nested AND/OR groups, validation, and preview.

Components expose semantic variants and states rather than arbitrary page-specific
color classes.

## Required interaction states

Every data-backed screen designs and tests: loading/skeleton, empty, success,
partial/stale, permission denied, not found, validation error, network error, and
retry. Destructive operations require an alert dialog naming the resource and
consequence. API-key creation uses one-time reveal with explicit copy and
acknowledgement; subsequent views show only prefix and metadata.

Charts include a textual summary and accessible data table or equivalent. Icon-only
controls require accessible names. Focus order follows visual order; focus indicators
do not rely on color alone. Motion respects `prefers-reduced-motion`.

## Screen-specific product intent

- **Login/onboarding:** authentication and organization creation are separate;
  nonfunctional social-login controls are omitted.
- **Organization selector:** show membership role and meaningful empty state;
  organization cards are semantic links, not nested interactive controls.
- **Flags:** dense, filterable inventory with environment values, state, owner,
  tags, and URL-backed pagination.
- **Flag editor:** typed values, unsaved-change protection, explicit precedence,
  evaluation preview, immutable version timeline, comparison, and restore.
- **API keys:** environment grouping, prefix/created/last-used/revoked metadata,
  one-time secret dialog, rotation, and revocation confirmations.
- **Members:** active/pending sections, role constraints, expiry/resend/revoke,
  and prevention of removing the last owner.
- **Activity:** real latency/error/evaluation summaries plus audit actor, action,
  environment, reason, correlation, and structured diff; filters live in the URL.

## Implementation guardrails

Do not copy CDN Tailwind configuration into runtime pages, import fonts per screen,
retain `href="#"`, render fake charts, or ship hard-coded project/member/audit data
as functionality. Material Symbols require a bundling/licensing decision. Retrieve
the original logo through Stitch when the connector becomes available; until then,
use a temporary text wordmark explicitly marked as such rather than recreating the
asset from memory.
