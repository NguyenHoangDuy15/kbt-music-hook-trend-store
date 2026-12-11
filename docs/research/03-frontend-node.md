# Node.js Frontend Stack for TikTok US Trend Warehouse Explorer (Dec 2026)

> Intended destination: /private/tmp/claude-501/s/908911137211/scratchpad/research_notes/Kiến trúc kho trend TikTok US/frontend_node.md (could not be written there: the researcher session was in plan mode, which only allowed edits to this plan file).
> Notes legend: "[verified]" = confirmed by a fetch/search this session (Dec 11 2026). "[not re-verified]" = canonical doc URL from background knowledge, not re-checked this session. The writer should treat those as lower confidence.

## Q1. What is the simplest stack that still scales and is easy to learn step by step? (framework, UI kit, tables, data fetching/types, auth, tooling)

### Takeaway
Recommended: **Vite 8 + React 19 SPA + TanStack Router**, with TanStack Query, a generated typed client (start with **openapi-typescript + openapi-fetch**, or **@hey-api/openapi-ts** for a full SDK with TanStack Query hooks), **shadcn/ui (Tailwind v4, Base UI default)** plus **TanStack Table** in manual/server mode, and **pnpm + Node 24 LTS + Biome + Vitest + Playwright**. The C# API already owns data and auth, so an SSR meta-framework such as Next.js adds a server tier, caching semantics and RSC concepts the app does not need. Run **Metabase** in docker-compose next to it for ad-hoc SQL.

### Cited Findings

**Framework versions and status (Dec 2026)**
- Next.js 16 shipped on Oct 21 2025 with Cache Components, stable Turbopack and React Compiler support. Minor releases followed: 16.1 (Turbopack FS cache, bundle analyzer, `next upgrade`), 16.2 (Mar 18 2026, adapters and rendering performance), 16.3 (~Jun 2026, "biggest update since 16.0") and 16.4 (lazy compilation, React 19.3 features, Cache Components improvements) — [Next.js 16 blog](https://nextjs.org/blog/next-16), [16.2](https://nextjs.org/blog/next-16-2), [16.3](https://nextjs.org/blog/next-16-3), [16.4](https://nextjs.org/blog/next-16-4) [verified via search; the 16.4 date was not found]
- Vite 8 went stable on Mar 12 2026. It replaces esbuild+Rollup with the Rust bundler **Rolldown**. Rolldown 1.0 went stable in May 2026, and Vite 8.1 shipped on Jun 23 2026 — [Vite 8 announcement](https://vite.dev/blog/announcing-vite8), [Rolldown 1.0](https://voidzero.dev/posts/announcing-rolldown-1-0), [The Register](https://theregister.com/2026/03/16/vite_8_rolldown) [verified via search]
- TanStack Start 1.0 went stable on Oct 13 2026 and requires Vite 8. Its SPA mode prerenders only the root route as the shell — [TanStack Start 1.0 blog](https://tanstack.com/blog/tanstack-start-1-0), [Start SPA mode docs](https://tanstack.com/start/latest/docs/framework/react/guide/spa-mode) [verified via search]
- **React Router is now on v8.** The latest version is 8.5.4 (Dec 9 2026). v8.0.0 removed the `react-router-dom` package and adopted the future-flag behaviors. 8.5.0 (Oct 19 2026) added an unstable "API-only Framework Mode". SPA mode is still `ssr: false` in `react-router.config.ts` — [React Router changelog](https://reactrouter.com/changelog), [React Router SPA how-to](https://reactrouter.com/how-to/spa) [verified by fetch]. One search summary gave the v8 release date as Jun 17 2026, but I could not see it in the changelog excerpt.
- **Remix 3 has dropped React** and was still pre-release, with an RC announced around Aug 31 2026. There is no upgrade path from Remix 2. Remix 2 apps are pointed to React Router as their continuation — [Remix 3 RC blog](https://remix.run/blog/remix-3-release-candidate), [InfoQ: Remix v3 drops React](https://www.infoq.com/news/2025/08/remix-run-v3-drops-react) [verified via search]
- State of JS 2025 (published ~Feb/Mar 2026): usage was webpack 86.4% vs Vite 84.4%, but Vite leads strongly on satisfaction. Next.js leads meta-framework usage, but its satisfaction is declining, and the survey says the "main battle has moved to meta-frameworks" — [State of JS 2025 meta-frameworks](https://2025.stateofjs.com/en-US/libraries/meta-frameworks/), [InfoQ summary](https://www.infoq.com/news/2026/03/state-of-js-survey-2025), [heise](https://heise.de/-11171168) [verified via search. Sources disagree on the sample size (13,002 vs 25k+)]
- Next.js can produce a pure static SPA with `output: 'export'`, but that mode loses server features such as middleware, ISR and server actions — [Next.js static exports guide](https://nextjs.org/docs/app/guides/static-exports) [not re-verified]

**UI kit**
- shadcn/ui timeline: Tailwind v4 + React 19 support (Feb 2025). Radix-or-Base-UI choice (Dec 2025). Full Base UI docs (Jan 2026). Blocks incl. Chart and Data Table for both Radix and Base UI (Feb 2026). CLI v4 with a `--base` flag (Mar 2026). "Eject" moved shared utilities into a standalone `shadcn/tailwind.css` (May 2026). **Base UI became the default in Jul 2026**, and Radix is still supported — [shadcn changelog](https://ui.shadcn.com/docs/changelog), [Base UI default](https://ui.shadcn.com/docs/changelog/2026-07-base-ui-default), [Tailwind v4 guide](https://ui.shadcn.com/docs/tailwind-v4), [Blocks Feb 2026](https://ui.shadcn.com/docs/changelog/2026-02-blocks) [verified via search]
- shadcn's built-in Chart component wraps Recharts (the Tailwind v4 upgrade guide includes a step to "update colors for charts") — [shadcn Tailwind v4 docs](https://ui.shadcn.com/docs/tailwind-v4) [verified via search; the Recharts dependency itself was not re-verified]
- Mantine (hooks, a batteries-included `@mantine/dates` and `@mantine/charts` on Recharts) and Ant Design (an enterprise admin kit with a heavy design language, its own Table and ProComponents) are viable alternatives — [mantine.dev](https://mantine.dev), [ant.design](https://ant.design) [not re-verified; current major versions were not checked this session]

**Data tables**
- AG Grid's **Server-Side Row Model is Enterprise-only (paid)**. Community gets only the Client-Side and Infinite row models — [AG Grid row models](https://www.ag-grid.com/react-data-grid/row-models.md), [SSRM docs](https://www.ag-grid.com/react-data-grid/server-side-model/) [verified via search]
- TanStack Table is headless and MIT-licensed. Server-side pagination, sorting and filtering use `manualPagination`, `manualSorting`, `manualFiltering` plus `rowCount`/`pageCount`, with state wired to TanStack Query keys — [TanStack Table pagination guide](https://tanstack.com/table/latest/docs/guide/pagination) [not re-verified: the fetch returned 404 on Dec 11 2026 and the URL may have moved]. shadcn ships a Data Table block built on it — [shadcn Blocks](https://ui.shadcn.com/docs/changelog/2026-02-blocks) [verified]

**Data fetching and typed OpenAPI clients**
- **openapi-typescript** generates a single `.d.ts` (paths/components) and no runtime functions. Calls go through the tiny `openapi-fetch` wrapper, and `openapi-react-query` adds TanStack Query hooks. It is the smallest choice — [DEV comparison 2026](https://dev.to/nyaomaru/which-openapi-codegen-should-you-choose-openapi-typescript-vs-hey-api-vs-orval-vs-kubb-100p), [pkgpulse](https://www.pkgpulse.com/guides/orval-vs-openapi-typescript-vs-kubb-openapi-client-2026) [verified via search; openapi-react-query not re-verified]
- **@hey-api/openapi-ts** is the most-downloaded SDK-style generator, with ~8.3M weekly npm downloads in the week to Nov 24 2026. It is **still 0.x**, so expect breaking changes between minors. It has a TanStack Query plugin — [DEV comparison](https://dev.to/nyaomaru/which-openapi-codegen-should-you-choose-openapi-typescript-vs-hey-api-vs-orval-vs-kubb-100p), [npm](https://npmjs.com/package/@hey-api/openapi-ts) [verified via search; the TanStack plugin was not re-verified]
- **Orval** is best if you want TanStack Query hooks + Zod + MSW mocks + Faker generated from the spec. Its output is much larger: one benchmark measured ~2,719 files / 14 MB vs 16 files / 2.9 MB for Hey API. Speed benchmarks conflict between sources — [DEV comparison](https://dev.to/nyaomaru/which-openapi-codegen-should-you-choose-openapi-typescript-vs-hey-api-vs-orval-vs-kubb-100p), [zenn.dev benchmark](https://zenn.dev/chocolat0w0/articles/ded07e81d2f7c1) [verified via search; blog-quality sources]
- Kiota (Microsoft) generates TS clients that fit the .NET ecosystem, but they are not idiomatic for React/TanStack Query, so it is rejected for this frontend. ASP.NET Core 9+ emits OpenAPI via `Microsoft.AspNetCore.OpenApi` — [Kiota docs](https://learn.microsoft.com/openapi/kiota/overview) [not re-verified]

**Auth**
- **Auth.js (NextAuth) is now maintained by the Better Auth team.** It still gets security fixes, and new projects are encouraged toward Better Auth. Better Auth itself "joins Vercel" per its blog — [Better Auth: Auth.js joins](https://better-auth.com/blog/authjs-joins-better-auth), [GitHub discussion #13252](https://github.com/nextauthjs/next-auth/discussions/13252), [Better Auth joins Vercel](https://better-auth.com/blog/better-auth-joins-vercel) [verified via search; dates disagree (Sep vs Oct 2025)]
- Inference for this architecture: the C# API is the resource server. In a SPA, use OIDC Authorization Code + PKCE with a browser library (e.g. `oidc-client-ts`/`react-oidc-context`) against Keycloak/Entra ID/Authentik, and have ASP.NET Core validate JWTs with `AddJwtBearer`. Auth.js and Better Auth assume a Node server, so they fit Next.js/TanStack Start, not a static SPA. Clerk works but is a paid SaaS dependency for an internal tool. [no source fetched this session; see Gaps]

**Tooling**
- Node.js: **Node 24 "Krypton" is LTS** and **Node 26 was promoted to LTS in Oct 2026** (26.0.0 shipped Apr 2026; maintenance from Oct 2027; EOL Apr 2029). Node 26 is the last line under the old odd/even model. From Node 27, there is one major per year and every release becomes LTS (27.0.0 Apr 2027, LTS Oct 2027) — [Node.js: Evolving the release schedule](https://nodejs.org/en/blog/announcements/evolving-the-nodejs-release-schedule), [Node.js releases](https://nodejs.org/en/about/releases/) [verified via search]. Node 22 is in maintenance LTS and reaches EOL around Apr 2027 [not re-verified].
- Biome v2 is the "first JS/TS linter with type-aware rules that doesn't rely on the TypeScript compiler". Its type-aware rules are a subset of typescript-eslint's (~423 rules vs ESLint 9's 700+), and there are no custom ESLint plugins. Migration is `biome migrate eslint --write` — [Biome v2 blog](https://biomejs.dev/blog/biome-v2/), [Better Stack comparison](https://betterstack.com/community/guides/scaling-nodejs/biome-eslint/) [verified via search; speed claims (4x to 56x) come from blogs and conflict]
- pnpm, Vitest (Vite-native unit tests) and Playwright (E2E) are the standard choices, but their versions were not checked this session — [pnpm.io](https://pnpm.io), [vitest.dev](https://vitest.dev), [playwright.dev](https://playwright.dev) [not re-verified]

**BI tools alongside the custom app**
- Use-case split: Metabase for business metrics and self-serve questions over an app/warehouse DB (easiest for non-technical users). Superset for heavy SQL analytics over a warehouse (most complete fully-OSS option, steeper setup). Grafana for infra and time-series monitoring — [modern-datatools comparison](https://www.modern-datatools.com/compare/metabase-vs-superset-vs-grafana), [PostHog OSS BI comparison](https://posthog.com/compare/best-open-source-bi-tools), [devtoolpicks 2026](https://devtoolpicks.com/blog/metabase-vs-grafana-vs-superset-indie-hackers-2026) [verified via search; vendor/blog sources]
- A small self-hosted Metabase is estimated at ~$10–20/month plus its Postgres app DB — [devtoolpicks](https://devtoolpicks.com/blog/metabase-vs-grafana-vs-superset-indie-hackers-2026) [blog estimate]
- NocoDB (Airtable-like CRUD over Postgres) and pgAdmin/DBeaver (DBA/SQL IDEs) are developer tools, not end-user analytics [not re-verified this session]

### Inferences
- **Framework decision:**
  - **Pick: Vite 8 + React 19 + TanStack Router (file-based, type-safe search params).** Typed URL search params suit dashboard filter state (date range, hashtag, sound ID, sort). It deploys as static files (nginx, or served by ASP.NET Core `UseStaticFiles`/`MapFallbackToFile`) and has a single runtime (the browser), so there is no BFF to learn.
  - **Upgrade path:** if you later need a Node BFF (cookie-session auth, server-side secret signing), TanStack Start 1.0 builds on the same router and Vite 8.
  - **Reject Next.js 16** for this use case. SSR/SEO is not needed, and the RSC/Cache Components/server-actions mental model is the steepest learning curve. It also duplicates the C# backend. It remains the "safe default" with the most tutorials if the learner prefers it, but then use client components plus TanStack Query.
  - **Reject React Router v8 framework mode / Remix.** It is fine, but the Remix 3 non-React pivot and the v7→v8 churn add confusion for a learner. React Router in plain SPA mode is an acceptable second choice.
  - **Reject SvelteKit/Nuxt.** They are good, but the React ecosystem (shadcn, TanStack Table, ECharts wrappers, AG Grid) is larger for data dashboards, and the other researchers' choices are probably React-centric.
- **UI kit decision:**
  - **Pick: shadcn/ui + Tailwind v4.** You own the code, it has Data Table and Chart blocks, it is the most AI- and tutorial-friendly, and Base UI is now the default.
  - **Mantine** is the best alternative if you want a batteries-included, npm-installed kit with date pickers and less CSS to write. It is arguably easier for a backend-leaning learner.
  - **Ant Design** is the most complete admin kit, but its design language is heavy and harder to restyle.
- **Table decision:**
  - **Pick: TanStack Table (manual mode) + TanStack Query.** The C# API does paging, sorting and filtering, which matches warehouse-scale data.
  - **Reject AG Grid Community** for server-side work because its SSRM is Enterprise-only. Its Infinite Row Model could suffice, and it is a quick win for spreadsheet-like exploration of small result sets.
- **Codegen decision:**
  - **Start with openapi-typescript + openapi-fetch.** It is the least magic, generates zero runtime code and is easy to understand.
  - **Move to Hey API (or Orval) when you want generated `queryOptions`/hooks.** Hey API is still 0.x, so pin its version. Orval is the better fit if MSW mocks matter for front-end dev before the API is ready.
  - Re-run codegen in CI from the ASP.NET Core OpenAPI document.
- **Auth path:**
  - Phase 0: none locally.
  - Phase 1: an OIDC provider (Keycloak/Authentik/Entra ID) with PKCE in the SPA and JWT bearer validation in ASP.NET Core.
  - Avoid Auth.js for a SPA. Avoid ASP.NET Identity-issued JWTs unless you want the C# app to be the identity provider.
- **Tooling:**
  - Use pnpm with Node 24 LTS (Node 26 LTS is also fine for a new project in Dec 2026).
  - Use Biome for a single fast lint+format tool for a learner. Switch to ESLint flat config + typescript-eslint only if you need specific plugins (e.g. `eslint-plugin-react-hooks`, `@tanstack/eslint-plugin-query`).
  - Use Vitest for units and Playwright for E2E.
- **Metabase alongside:** add Metabase in docker-compose pointing at the warehouse with a read-only role. Analysts get ad-hoc SQL and charts immediately, and the custom app focuses on bespoke views (video preview, UMAP map, sound-rank drilldowns) that BI tools handle poorly. Superset is an option if the warehouse is large and users are SQL-heavy. Grafana is only for pipeline/infra monitoring.
- **Learning order:**
  1. Vite + React + TS
  2. TanStack Router routes
  3. TanStack Query + generated client
  4. shadcn layout
  5. TanStack Table server mode
  6. ECharts charts
  7. Video preview
  8. OIDC

### Gaps
- Exact current versions of TanStack Query/Router/Table, Mantine, Ant Design, Recharts (3.11 seen), pnpm, Vitest, Playwright and Tailwind (4.x) were not verified this session.
- The exact Next.js 16.4 release date, and whether a Next.js 17 exists by Dec 2026, were not confirmed.
- The React Router v8 release date and its Node/React baseline were not visible in the fetched excerpt.
- The TanStack Table pagination doc URL returned 404 on Dec 11 2026, so the manual-pagination API names come from prior knowledge.
- No authoritative Dec 2026 source was fetched for the OIDC-in-SPA recommendation or for Clerk pricing.
- Current Metabase/Superset versions and Docker images were not checked. One "2026 showdown" article citing Metabase 0.50/Superset 3.0 looked unreliable and was disregarded.

## Q2. Which chart library best covers the listed chart types with least effort?

### Takeaway
**Apache ECharts 6 (via `echarts-for-react` or a thin custom hook)** covers all the requested chart types out of the box: time series with dataZoom, bar, treemap, calendar/cartesian heatmap, scatter (with jitter/beeswarm and large-mode), word cloud via the `echarts-wordcloud` extension, and 2D embedding scatter via `scatterGL`/large mode. Recharts (used by shadcn charts and Tremor) is simpler for basic line/bar/area, but it has **no heatmap** or word cloud and struggles with large point counts. For UMAP maps with more than ~100k points, use a dedicated WebGL scatter (regl-scatterplot or deck.gl).

### Cited Findings
- ECharts 6.0 was released Aug 7 2025, and 6.1 is the latest listed. New in v6: beeswarm and scatter jitter (useful for views vs followers with overlapping points), a new default theme (a v5 theme file is provided), dynamic theme switching, reusable custom series (violin, contour, bar-range via `echarts-custom-series`), axis-label anti-overlap, and visualMap `unboundedRange` — [ECharts 6 features](https://echarts.apache.org/handbook/en/basics/release-note/v6-feature), [6.1.0 release note](https://centos.cs.utah.edu/echarts/6.1.0/RELEASE_NOTE.txt) [verified via search]
- ECharts has built-in series types for line, bar, scatter/effectScatter, heatmap (cartesian and calendar), treemap, sunburst, graph and others, plus dataZoom and Canvas/SVG renderers. Word cloud is the separate `echarts-wordcloud` extension (ecomfe), and GPU scatter (`scatterGL`) is in `echarts-gl` — [ECharts examples](https://echarts.apache.org/examples/en/index.html), [echarts-wordcloud](https://github.com/ecomfe/echarts-wordcloud), [echarts-gl](https://github.com/ecomfe/echarts-gl) [not re-verified this session; React 19 / ECharts 6 compatibility of echarts-for-react and echarts-wordcloud not checked]
- Recharts 3.0 rewrote its state management, added ~3,500 tests and turned on `accessibilityLayer` by default. Releases ran through 3.11 in 2026. It has documented **Treemap** and **Scatter**. **No native heatmap was found in any version**, so one must be hand-built from Rectangles — [Recharts 3.0.0 release](https://newreleases.io/project/npm/recharts/release/3.0.0), [Recharts 3.11.0](https://newreleases.io/project/npm/recharts/release/3.11.0), [Recharts Treemap API](https://recharts.github.io/en-US/api/Treemap/) [verified via search]
- Tremor was acquired by Vercel, and all Tremor products including Blocks are now free/open source (MIT). It is built on **Recharts** + Radix + Tailwind and has 35+ dashboard components, so it inherits Recharts' chart-type limits — [Vercel acquires Tremor](https://vercel.com/blog/vercel-acquires-tremor), [tremor.so](https://tremor.so/) [verified via search]
- regl-scatterplot (WebGL) can draw up to ~20 million points with smooth pan/zoom and fast lasso selection, which fits UMAP hook-embedding maps — [JOSS paper](https://joss.theoj.org/papers/10.21105/joss.05275.pdf), [npm regl-scatterplot](https://www.npmjs.com/package/regl-scatterplot) [verified via search]
- In deck.gl, performance on MacBook Pros typically starts dropping somewhere between 1 and 10M points. Appending rows rebuilds all buffers — [deck.gl issue #3068](https://github.com/uber/deck.gl/issues/3068), [deck.gl performance guide](https://deck.gl/docs/developer-guide/performance) [verified via search]. Nomic's `deepscatter` is another option for very large embedding maps — [deepscatter](https://www.github.com/nomic-ai/deepscatter) [search result only]
- Nivo (D3-based React components with heatmap, treemap, calendar, scatter, swarmplot), visx (low-level D3 primitives from Airbnb, maximum control but the most code) and Observable Plot (a concise grammar-of-graphics, not React-native, ideal for exploratory static charts) are alternatives — [nivo.rocks](https://nivo.rocks), [airbnb.io/visx](https://airbnb.io/visx), [observablehq.com/plot](https://observablehq.com/plot/) [not re-verified this session]

**Coverage matrix** (inference from the findings above):

| Chart need | ECharts 6 | Recharts 3 / Tremor / shadcn charts | Nivo | visx | Observable Plot |
|---|---|---|---|---|---|
| Time series (sound rank over time, view velocity) with zoom/brush | Yes; built-in dataZoom, inverse Y for rank | Yes; Brush, basic | Yes | Manual | Yes, static |
| Bar / treemap of hashtags | Yes / yes, with drilldown | Yes / yes | Yes / yes | Manual | Bar yes; treemap via d3 |
| Heatmap (hour × weekday) | Yes, native | **No**, custom build | Yes | Manual | Yes (cell mark) |
| Scatter views vs followers (log axes, many points) | Yes; log axis, large mode, jitter | Yes, but SVG is slow beyond a few thousand points | Yes (SVG/canvas) | Manual | Yes |
| Word cloud of hooks | Extension (`echarts-wordcloud`) | No | No (not in core) | `@visx/wordcloud` | No |
| UMAP 2D embedding map | OK up to ~100k with large/scatterGL | Poor | Poor | Poor | Poor |

### Inferences
- **Pick ECharts 6 as the single chart library.** It is the only option that covers all six chart types with configuration rather than custom code, and canvas rendering handles larger point counts than SVG libraries.
  - Its learning cost is a big JSON `option` object, which is actually easy for beginners to copy from the examples gallery. It is less "React-y" and less Tailwind-themable than Recharts.
  - Wrap it in a small `<EChart option={...} />` component, using `echarts/core` with tree-shaken imports to keep the bundle reasonable.
- **Optional:** keep shadcn Chart (Recharts) for simple KPI sparklines/area cards to match the design system. Don't build heatmaps or word clouds on it.
- **UMAP map:** start with an ECharts scatter (large mode) for under ~50–100k points. Switch to **regl-scatterplot** (lasso → select hooks → show details/video) or deck.gl `ScatterplotLayer` if the hook-embedding count reaches the hundreds of thousands or more.
- **Rejected:**
  - Tremor: Recharts-limited, no heatmap or word cloud.
  - visx: too much code for a learner.
  - Observable Plot: great for notebooks, but less interactive and not React-first.
  - Nivo: good coverage but SVG/perf limits and no word cloud. It is the second choice if a declarative React-component API is preferred.

### Gaps
- Not verified: compatibility of `echarts-for-react` (and `echarts-wordcloud`) with ECharts 6 and React 19 as of Dec 2026. Fallback: a ~20-line `useEffect` wrapper around `echarts.init`.
- No 2026 benchmark comparing ECharts large-mode scatter vs regl-scatterplot on the same data was found.
- Current versions of Nivo, visx and Observable Plot were not checked.

## Q3. Video/media preview: TikTok embeds vs stored MP4 (MinIO/R2 signed URLs), and ToS considerations

### Takeaway
For an internal browser, prefer the **official TikTok Embed Player (`https://www.tiktok.com/player/v1/{id}`) iframe**. It is TikTok-sanctioned, requires no storage, has a postMessage control API, and the legacy Embed Videos (oEmbed/embed.js blockquote) is being deprecated. Storing and replaying MP4s that were obtained by scraping/downloading conflicts with TikTok's US ToS §3.4 (no automated extraction without written approval) and with creators' and rights holders' rights. Only serve MP4s from MinIO/R2 via short-lived signed URLs if they were obtained through an approved channel (e.g. Research API/Content Posting with rights, or licensed), and get legal review.

### Cited Findings
- **Embed Player:**
  - URL: `https://www.tiktok.com/player/v1/{tiktok_post_id}`, inside an iframe. Custom playlists: `?playlist=id2,id3` (max 20 unique posts). Native public playlists: `?listType=playlist&list={id}`.
  - Query params (defaults): `controls`=1, `progress_bar`=1, `play_button`=1, `volume_control`=1, `fullscreen_button`=1, `timestamp`=1, `loop`=0, `autoplay`=0, `music_info`=0, `description`=0, `rel`=1, `native_context_menu`=1, `closed_caption`=1, `force_muted`=0.
  - Host→player postMessage: `play`, `pause`, `seekTo`, `mute`, `unMute`, `navigateTo` (the body includes `'x-tiktok-player': true`).
  - Player→host events: `onPlayerReady`, `onStateChange` (-1 init / 0 ended / 1 playing / 2 paused / 3 buffering), `onCurrentTime`, `onMute`, `onVolumeChange`, `onPlayerError` (1001 invalid video, 2001 server error, 3001 playback error, 3002 autoplay blocked).
  - Source: [TikTok Embed Player docs](https://developers.tiktok.com/docs/en/embed-player) [verified by fetch]
- **Rate limits:** "TikTok may apply usage limits to embedded players on a per-domain basis". Under unusually high volume the player becomes temporarily unavailable and resumes automatically. No thresholds are published — [Embed Player docs](https://developers.tiktok.com/docs/en/embed-player) [verified by fetch]
- **Deprecation:** TikTok's Embed Videos page (oEmbed + `embed.js` blockquote) says it "will be deprecated soon", that existing integrations migrate automatically, and recommends Embed Player for new integrations. The developer changelog was last updated Nov 30 2026, and Embed Player docs added a code example on Jun 4 2026 — [Embed Videos docs](https://developers.tiktok.com/docs/en/embed-videos), [TikTok dev changelog](https://developers.tiktok.com/doc/changelog) [verified via search]
- No official "Embed Player v2" exists in the docs. Only the `/player/v1/` path is documented — [Embed Player docs](https://developers.tiktok.com/docs/en/embed-player) [verified]
- **US Terms of Service (last updated Jul 15 2026):**
  - §3.4 prohibits users from trying to "scrape, crawl, export or otherwise extract any data or content in any form, for any purpose, from the Platform using any automated system or software, including automated 'bots'" without written approval from **TikTok USDS Joint Venture**. It also restricts commercial use "unless permitted by TikTok USDS Joint Venture or the user".
  - §3.5: TikTok or the rights holders "retain all rights in and to the TikTok Content".
  - §1 lists "the TikTok embeddable media player" as part of the Services, so embedding is a sanctioned use.
  - Source: [TikTok US Terms of Service](https://www.tiktok.com/legal/page/us/terms-of-service/en) [verified by fetch]
- The legal entity in the US terms is now **TikTok USDS Joint Venture**, per compliance trackers and the ToS — [ConductAtlas ToS provision](https://conductatlas.com/platform/tiktok/tiktok-terms-of-service/prohibition-on-scraping-and-data-extraction/) [verified via search]

### Inferences
- **Recommended UX:**
  - A `<TikTokPlayer id>` component that renders the v1 iframe lazily (only on hover or row expand, or with IntersectionObserver) to avoid per-domain rate limits.
  - Use `autoplay=0` or `force_muted=1`, and `music_info=1&description=1` for trend context (sound name).
  - Listen for `onPlayerError` to handle deleted/private videos (1001) gracefully with a fallback to stored metadata/thumbnail.
  - Use postMessage `seekTo` to jump to the hook segment (first ~3s).
- **Embeds vs stored MP4:**
  - Embeds respect deletions and privacy changes automatically, which is a compliance plus.
  - Stored MP4s give offline/reliable playback, frame-accurate analysis and no rate limits, but they create copyright and ToS exposure.
  - If the pipeline already stores media under some approved basis, serve it via short-lived presigned GET URLs minted by the C# API (MinIO/S3 SDK, R2 S3-compatible presign) with `<video preload="none">`, and never expose bucket credentials to the frontend.
  - Keep a retention/deletion policy synced with "video no longer available" signals.
- **Display-API alternative:** TikTok's Display API (video.list/query via user OAuth) is for a user's own content and is not a trend-browsing solution — [Display API overview](https://developers.tiktok.com/docs/en/display-api-overview) [search result only, not fetched]

### Gaps
- TikTok Developer Terms of Service text (separate from the user ToS) was not fetched. Embed-specific restrictions there (e.g. no overlaying or modifying the player, attribution) are unconfirmed.
- Whether TikTok Research API terms permit storing video files was not checked (likely covered by another researcher).
- The exact oEmbed endpoint behavior and deprecation date were not confirmed.
- No legal opinion: copyright and fair-use questions for internal analysis need counsel.
