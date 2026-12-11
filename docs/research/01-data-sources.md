# Data sources for TikTok US trending videos and sounds ($0–$10/month), verified 11 Dec 2026

> Intended path: /private/tmp/claude-501/s/908911137211/scratchpad/research_notes/Kiến trúc kho trend TikTok US/data_sources.md (plan mode was on, so I could not write there; this plan file holds the notes instead).
> Pages that render with JavaScript (the business-api.tiktok.com portal docs, Creative Center trend pages) came back empty or as navigation only. Facts about those pages come from mirrors or third parties, and each one is marked.

## Q1. Which claims hold, which are wrong or outdated, and which could not be checked?

### Takeaway
Most of the TikTok Discovery API claims hold. I got the endpoint names and parameters from a Go SDK that mirrors the official docs. The music endpoints need a TikTok **account** token, not an advertiser token. Two Apify prices are wrong or about to change: khadinakbar is "from $3.00/1k", not ~$0.90, and benthepythondev rises to $3.00/1k on 21 Dec 2026. The Creative Center songs board really is gone from the public view. I could not verify the TikTok One "Top 100" chart, whether Chartmetric is still fresh, or ScrapeBadger's free-credit amount.

### Cited Findings

**TikTok Discovery API (business-api.tiktok.com, v1.3)**
- Endpoints in the official v1.3 reference: `/discovery/trending_list/` (popular hashtags), `/discovery/detail/` (one hashtag, which needs a hashtag_id returned by trending_list), `/discovery/cml/trending_list/` (popular Commercial Music Library tracks) and `/discovery/cml/video_list/` (videos for a track) — [TikTok API reference v1.3](https://business-api.tiktok.com/portal/docs/api-reference/v1.3); [Get details of a popular hashtag](https://business-api.tiktok.com/portal/docs/get-details-of-a-popular-hashtag/v1.3). The overview page could not be fetched; it returned only its title — [Discovery API Overview](https://business-api.tiktok.com/portal/docs/discovery-api-overview/v1.3)
- Request and response shapes. Source: the Go SDK `bububa/tiktok-business`, a third-party mirror of the docs — [pkg.go.dev discovery](https://pkg.go.dev/github.com/bububa/tiktok-business/model/discovery)
  - Hashtag **TrendingListRequest**: `advertiser_id` (from `advertiser_ids` returned by `/oauth2/access_token/`), `discovery_type`=HASHTAG (the only value), `country_code` (default US), `category_name` (industry, default ALL, e.g. FOOD_AND_BEVERAGE), `date_range` ∈ `1DAY|7DAY|30DAY|120DAY` (default 7DAY). **Confirms the 1/7/30/120-day claim.**
  - **VideoListRequest**: `advertiser_id`, `discovery_type`, `hashtag_ids` (max 10), `country_code`, `date_range`. Returns the **top 20 videos per hashtag**, as claimed.
  - **Hashtag** response: `hashtag_id`, `hashtag_name`, `rank_position`, `rank_change` (the value "NEW" means it was not in the top 200 last period), `views`, `views_global_lifetime`, `posts`, `posts_global_lifetime`, `top_country_list` (top 5), `hashtag_status` ONLINE/OFFLINE, `trending_history` (≤30 days), `audience_insights` (ages), `top_video_list`.
  - **Video** object holds only `video_id`, `embed_url` and `share_url`. There are **no play/like counts, no caption and no author**, so each video has to be fetched again from another source to get its stats.
  - **CMLTrendingListRequest**: `business_id` (= `open_id` from `/tt_user/oauth2/token/`), `genre` (default ALL), `country_code` (default US), `date_range` ∈ `1DAY|7DAY|30DAY|90DAY`. **Confirms 1/7/30/90.**
  - **CML** response: `commercial_music_id`, `commercial_music_name`, `duration`, `thumbnail_url`, `artist`, `preview_url` (**valid for 6 h**), `genres`, `rank_position`, `trending_history` (≤30 days, with daily rank and views), `full_duration_song_clip`, `trending_song_clip` (`song_clip_id`, usable as `music_sound_id` when publishing), `top_video_list` (top 20 videos).
  - The SDK also has keyword endpoints that take `business_id`. SearchRequest returns **20 trending search keywords** and SearchKeywordRequest returns recommended keywords for a query (≤255 chars). The SDK page did not give their exact paths.
- "Up to 100 trending CML tracks": a third-party wrapper says its endpoint returns up to 100 tracks filtered by genre and time window — [bundle.social CML](https://info.bundle.social/api-reference/platforms/tiktok-music). I found no official confirmation of 100.
- Auth split: the hashtag endpoints take an advertiser access token, and the track endpoints (`cml/trending_list`, `cml/video_list`) need a TikTok account token — [search summary of the v1.3 docs](https://business-api.tiktok.com/portal/docs/api-reference/v1.3). One developer's probe showed `/discovery/cml/trending_list/` rejecting an advertiser token with **code 40105** — [GitHub PR #71/#72, from search snippet; PR #72 now returns 404](https://github.com/3zmd95-glitch/hello-github/pull/71)
- TikTok groups Discovery with the Organic APIs (Accounts, Mentions, TikTok One, Spark Ads Recommendation) — [About API for Business](https://ads.tiktok.com/help/article/marketing-api?lang=en)
- Approval: TikTok's developer FAQ says app review "may take several days to two weeks", and the guidelines say there is no official timeline and no guarantee of approval — [TikTok dev FAQ](https://developers.tiktok.com/docs/en/getting-started-faq); [App review guidelines](https://developers.tiktok.com/docs/en/app-review-guidelines). The **"~2–3 business days" claim is not verified.**
- Not verified: "100+ genres", any quota or rate limit for Discovery, and whether access is free. API for Business has no listed price, but I found no page that says so.

**Apify platform**
- Free plan is $0 with **$5/month** of platform usage. Starter is **$19/month** with $19 included. Scale is $199 and Business is $999. Compute units cost $0.2 on Free and Starter. Free allows 16 GB RAM and 5 concurrent runs, residential proxy is $8/GB, and when the free credit runs out, access is blocked until the next monthly cycle — [Apify pricing](https://apify.com/pricing). **Claim confirmed.**

**Apify actors**
- `apidojo/tiktok-scraper-api`: **$0.0003/post** (the header says "from $0.29/1k"), **$0.006/query** for user, search, hashtag and location queries, and $0.003 for music or single-post queries. On paid plans the query fee covers the first page (≤20 posts). On the **Free plan it runs in demo mode: 5 runs/month, max 10 items/run**. Input: `startUrls`, `keywords`, `hashtags`, `profiles`, `searchQueries`, `location` (ISO-2, 249 options), `sortType` (RELEVANCE|MOST_LIKED|DATE_POSTED), `dateRange` (YESTERDAY|THIS_WEEK|THIS_MONTH|…), `leastDiggs`/`mostDiggs`, `maxItems`. Output: `id`, `postPage`, `title`, `views`, `likes`, `comments`, `shares`, `bookmarks`, `hashtags`, `uploadedAt`, `channel.followers`, `video.duration`, `video.cover`, `song{title,artist,album,duration,cover}`. **No isAd and no locationCreated.** Usage: 1,604 users, rated 5.0 — [apidojo actor](https://apify.com/apidojo/tiktok-scraper-api). **Claim confirmed.**
- `nextgensda/tiktok-scraper`: **$0.18/1k videos**, $0.12/1k profiles, $0.06/1k sounds, comments and locations, plus $0.001 per run start. `region` (default US) is described as a catalogue filter, not a proxy. Other inputs: `hashtags`, `searches`, `sounds`, `feedItems` (For You), `postedWithinDays` (0/1/7/30/90/180), `sortBy`, `outputFormat` (native|clockworks|apidojo). Small user base: 45 users, 96.6% of runs succeed — [nextgensda actor](https://apify.com/nextgensda/tiktok-scraper). **Claim confirmed.**
- `benthepythondev/tiktok-trending-videos-scraper`: the price is **$0.80/1k plus $0.00005/start until 21 Dec 2026**. From that date the Free tier pays **$3.00/1k plus $0.005/start** (Bronze $2.85, Silver $2.70, Gold+ $2.55). The Store header says "from $0.65/1k", which does not match the README. Source is the **Explore feed (tiktok.com/explore) read from an IP in the chosen country; the actor does not use Creative Center**. Input: `countries` (default ["US"]), `categories` (21 Explore categories, default ["All"]), `maxVideosPerFeed` (1–2000, default 30). A Standby HTTP API takes `country`, `category` and `maxVideos` (≤50). Output: country, category, rank, video_id, url, description, created_at, language, duration_secs, cover_url, **is_ad**, play/like/comment/share/save counts, engagement_rate, hashtags, music_id, music_title, music_author, music_original, music_url, author_username, author_followers, author_verified, and more. It also writes a `TRENDS` key-value record listing recurring sounds, hashtags and creators. Only 17 users — [benthepythondev actor](https://apify.com/benthepythondev/tiktok-trending-videos-scraper). **Claim confirmed.**
- `khadinakbar/tiktok-sound-scraper`: the price is **"from $3.00 / 1,000 scraped tiktok sound"**, so the **~$0.90/1k claim is wrong or outdated**. Chart rows are billed at the sound price "until a chart price is live". Input: `trendingCharts` ∈ `top50`, `viral50` (**US charts only**), `region`, `searchQueries`, `soundUrls`, `clipIds`, `outputMode` (sounds|videos|sounds_and_videos), `maxSounds`, `maxVideosPerSound`, `chartHistory`, `commercialOnly`, `onlyNewSounds` (a free monitor), `freshData`. Output: `clipId`, `title`, `author`, `album`, `userCount`, `durationSeconds`, `coverUrl`, **`isCommerceMusic`, `hasCommerceRight`**, `isOriginal`, `canReuse`, Spotify/Apple/Amazon IDs, `chart`, `chartRank`, `chartTrend`. With `chartHistory` it adds `chartPrevRank`, **`chartRankChange`, `chartIsNew`**, `chartAppearances`, `chartFirstSeen` and `chartUsageGain`. Charts are cached for up to 6 h. The page does not name the data source ("TikTok's public sound data"). 182 users — [khadinakbar actor](https://apify.com/khadinakbar/tiktok-sound-scraper). **The field claims are confirmed; the price claim is not.**
- `kizukidata/tiktok-trending-sounds-scraper`: from $1.60/1k sound rows. The Free tier pays **$2.50/1k sound rows plus $10/1k sampled videos**. It samples the Explore feed per country and ranks sounds by how many sampled videos use them, so it **builds its own ranking rather than reading an official chart**. Its page states that "the songs list of the TikTok Creative Center now requires a logged-in business account". Output: rank, `rankChange`, `previousRank`, `isNew`, `soundId`, `soundTitle`, `soundAuthor`, `commercialUse`, `videosInSample`/`sampleSize`, `coverUrl`, `topVideoUrl`. Only 4 users — [kizukidata actor](https://apify.com/kizukidata/tiktok-trending-sounds-scraper)
- `clockworks/tiktok-scraper`: from **$1.70/1k results**, pay per event, with paid add-ons for date filters, likes filters, downloads and transcripts. `proxyCountryCode` is a plain input, and the page shows **no separate price for a "country add-on"**, so that claim is unverified. Output: `id`, `text`, `createTimeISO`, play/digg/share/comment/collectCount, `authorMeta.fans`, `musicMeta{musicId,musicName,musicAuthor,musicOriginal}`, **`locationCreated`, `isAd`**, `isSponsored`, `hasTikTokShopProduct`, `videoMeta{duration,coverUrl}`. **No isCommerceMusic.** 424,504 users, rated 4.76 — [clockworks actor](https://apify.com/clockworks/tiktok-scraper). **Claim confirmed except the country add-on.**

**EnsembleData**
- The Free Trial gives **50 units/day**, resets at 00:00 UTC, and needs no card. The page does not say how long the trial lasts. The cheapest paid plan is Wood at $100/month for 1,500 units/day — [EnsembleData pricing](https://ensembledata.com/pricing)
- `GET https://ensembledata.com/apis/tt/keyword/search` params: `name` (required), `period` (required) ∈ "0","1","7","30","90","180", `sorting` ("0" relevance, "1" most liked, "2" most recent), **`country`** (e.g. `us`), `match_exactly` (returns 10 posts/request when true), `get_author_stats` (raises the cost to 1 + number of posts returned), `cursor`, and `token` (16 chars). The call costs **1 unit and returns about 20 posts**. Pagination uses `nextCursor` and stops when it is absent — [EnsembleData docs](https://ensembledata.com/apis/docs); [pricing](https://ensembledata.com/pricing). **Claim confirmed.**
- Hashtag posts `/tt/hashtag/posts`: `name`, `cursor`, `token`. 1 unit returns 20 posts and **there is no country param**. Post info costs 2 units and music info 2 units. Music posts cost 1 unit for 10 posts — [docs](https://ensembledata.com/apis/docs); [pricing](https://ensembledata.com/pricing)
- SDKs: Python and JavaScript only. **No .NET SDK** was visible — [docs](https://ensembledata.com/apis/docs). The docs I read showed no trending endpoint.

**ScrapeCreators**
- `GET https://api.scrapecreators.com/v1/tiktok/get-trending-feed` with header `x-api-key`. Params: `region` (required; this is the **proxy country**, which "affects regional content availability, not where posts were created") and `trim`. Each call costs **1 credit**. The docs do not state how many items come back; the sample had 2. Response fields: `aweme_id`, `desc`, `desc_language`, **`region`**, `statistics{play,digg,comment,share,collect…}`, `video.cover`, `author{unique_id,region,…}`, `create_time`, **`is_ad`**, `url`. **The sample shows no `music` object and no `follower_count`** — [ScrapeCreators trending feed](https://docs.scrapecreators.com/v1/tiktok/get-trending-feed)
- The docs menu has **no popular songs, hashtags or creators endpoint**. It does have `/v1/tiktok/song`, `/v1/tiktok/song/videos`, `/v1/tiktok/search/keyword`, `/v1/tiktok/search/hashtag` and `/v1/tiktok/search/top` — [ScrapeCreators docs](https://docs.scrapecreators.com/v1/tiktok/get-trending-feed)
- Pricing: **100 free credits, plus up to 1,200 more claimable** (for example by starring the GitHub repo or answering a survey), no card required. Packs: $47 for 25k and $497 for 500k. Purchased credits never expire; the page does not say whether free credits expire. Cached results cost 0 credits. There are no rate limits; the vendor suggests staying under 500 concurrent requests — [scrapecreators.com](https://scrapecreators.com/). **The "one-time free credits" claim is consistent with this, but the page does not state it explicitly.**

**ScrapeBadger**
- Lists `/trending/videos` (Explore feed), `/trending/hashtags` (views plus creators) and **`/trending/songs` ("ranked by usage")**, at **8 credits each**. Takes a `region` param (US, GB, DE, BR, JP, ID and "20+ more"). `/regions` is free. Credits are charged only on 2xx responses — [ScrapeBadger TikTok](https://scrapebadger.com/tiktok-scraper). **The "8 credits/call" claim is confirmed.** **The "free 1,000 credits" claim is not verified**: the page says only "Free credits to start", and the price estimator did not load.

**Chartmetric**
- `GET https://api.chartmetric.com/api/charts/tiktok/tracks/{chart_type}` with `chart_type` ∈ `popular|breakout`, labelled "(V2 via CCC)", using the `cm_chart_cache_v2` pipeline. Params: `date` or `latest=true`, `interval=weekly` (the only value), `limit` ≤100, `offset` ≤9900, **`code2` (default US)**. Response under `obj`: `rank`, `rankDiff`, `rankTrend`, `peakRank`, `periodsOnChart`, `velocity7Day`, `isrc`, `name`, `artists`, `genre`, `previewUrl`. Auth is a Bearer JWT from `/api/token` — [Chartmetric chart_type](https://apidocs.chartmetric.com/reference/tag/charts/get/api/charts/tiktok/tracks/chart_type). An older `/api/charts/tiktok/tracks` endpoint also exists, as do `/tiktok/videos` and `/tiktok/users` charts — [Chartmetric tracks](https://apidocs.chartmetric.com/reference/tag/charts/get/api/charts/tiktok/tracks)
- **Unverified:** whether the data is still updated after Creative Center lost its songs board. The docs give no data-source or deprecation dates, and do not define "CCC". Chartmetric API pricing was not checked; it is likely far above $10.

**Bright Data**
- The docs, via search snippet, say "5,000 free credits every month, no credit card required… up to 5,000 TikTok records". After that, pay-as-you-go is $1.5/1k records. Another datasets docs page says "$2 credit" instead; that page looks outdated — [Bright Data TikTok docs](https://docs.brightdata.com/products/scrapers/tiktok/introduction); [datasets page](https://docs.brightdata.com/datasets/scrapers/tiktok/introduction). **Treat 5,000 records/month as likely but not directly verified on the pricing page.**

**Creative Center (manual)**
- The hashtag trend URL now shows the "TikTok One Creative Suite" header (Top Ads, Trends, Creative Studio, API, Commercial Music Library). It has **no songs or music tab**, and the trend list itself did not render for the fetcher — [Creative Center hashtag page](https://ads.tiktok.com/business/creativecenter/inspiration/popular/hashtag/pc/en)
- Third parties say the old Songs page and Keyword Insights page redirect away. One guide checked this on 22 Oct 2026 and says they may still exist for logged-in users — [GoMarble guide](https://www.gomarble.ai/library/guides/tiktok-creative-center/); [Outfeed](https://outfeed.ai/blog/tiktok-creative-center/). Buffer, in Nov 2026, says the "trends lists are currently undergoing some changes, and no trending audio is available" — [Buffer](https://buffer.com/resources/trending-songs-tiktok/). NovoAds says Creative Center is still live and free, but hashtag data has narrowed to ranked lists by industry — [NovoAds](https://novoads.ai/en/blog/tiktok-creative-center). kizukidata says songs now need a logged-in business account — [kizukidata](https://apify.com/kizukidata/tiktok-trending-sounds-scraper).
- **The exact removal date (~26 Sept 2026) was not found in any source.**

**TikTok One Top 100 content chart with a US creator filter**
- **Not verified.** Search found no TikTok One "Top 100" chart. The results were third-party follower rankings (Modash, Social Blade, HypeAuditor) and TikTok's editorial Discover List 2026 — [search results e.g. TikTok newsroom Discover List](https://newsroom.tiktok.com/discover-list-2026-meet-the-creators-to-watch?lang=en). The v1.3 reference does include a "TikTok One API" group — [TikTok One API reference](https://business-api.tiktok.com/portal/docs/tiktok-one/v1.3) (not fetched).

### Inferences
- Discovery API endpoints probably sit under `https://business-api.tiktok.com/open_api/v1.3/discovery/...` and use an `Access-Token` header, as other Business API v1.3 calls do. Confirm in the portal before coding.
- Getting the hashtag part requires an advertiser account (advertiser_id). The CML part requires a TikTok Business account that has gone through OAuth (`/tt_user/oauth2/token/`). Plan for two token flows.
- The ~10x price jump on benthepythondev on 21 Dec 2026 erases its cost advantage. At $3/1k, the $5 Apify credit buys about 1,600 videos/month.

### Gaps
- Discovery API quotas, rate limits, app approval criteria and data-use or retention terms (the portal is JS-rendered). A possibly relevant doc that I did not fetch: [US launch approval process](https://developers.tiktok.com/docs/en/us-launch-approval-process).
- ScrapeBadger's free credit amount and price per credit.
- Chartmetric's API price and whether its data is fresh after Sept 2026.
- The TikTok One Top 100 chart.

## Q2. What is the best mix for $0–$10/month?

### Takeaway
Use free official data for ranking, a free scraped volume source for video stats, and spend Apify's $5 free credit on gaps. In practice:
- **(a) Videos:** EnsembleData free keyword search with `country=us` (about 1,000 posts/day), plus the Discovery API hashtag top-20 video lists, with the video IDs filled in by a cheap actor.
- **(b) Sounds:** Discovery `cml/trending_list` with `country_code=US` (official ranks, free). The fallback is khadinakbar `top50`/`viral50` run weekly.
- **(c) Seeds:** Discovery hashtag `trending_list` (rank and rank_change) plus the trending search keywords endpoint, with the benthepythondev `TRENDS` record as an optional extra.

### Cited Findings
- EnsembleData's free tier is 50 units/day, and each keyword-search unit returns about 20 posts, so the ceiling is about 1,000 posts/day, or ~30k/month, for $0. It can filter by `country` and `period=1|7` and sort by most liked — [EnsembleData pricing](https://ensembledata.com/pricing); [docs](https://ensembledata.com/apis/docs)
- Discovery hashtag video_list returns the top 20 videos per hashtag (up to 10 hashtags per call), but only `video_id`, `embed_url` and `share_url` — [pkg.go.dev](https://pkg.go.dev/github.com/bububa/tiktok-business/model/discovery)
- nextgensda charges $0.18/1k videos, so the $5 Apify credit covers about 27k video lookups/month. apidojo charges $0.30/1k but is demo-limited on the Free plan (5 runs × 10 items) — [nextgensda](https://apify.com/nextgensda/tiktok-scraper); [apidojo](https://apify.com/apidojo/tiktok-scraper-api)
- benthepythondev reads the US Explore feed across 21 categories. That variety of categories helps get diverse hooks. From 21 Dec 2026 it costs $3/1k plus $0.005/start — [benthepythondev](https://apify.com/benthepythondev/tiktok-trending-videos-scraper)
- khadinakbar: the US Top 50 plus Viral 50 is 100 rows per run, at about $0.30/run on the $3/1k list price. Weekly runs cost about $1.30/month; daily runs about $9/month — [khadinakbar](https://apify.com/khadinakbar/tiktok-sound-scraper)
- ScrapeCreators trending feed costs 1 credit/call. The 100 free credits plus up to 1,200 bonus credits suit testing or a light daily pull, but music and follower fields are missing from the sample — [ScrapeCreators](https://docs.scrapecreators.com/v1/tiktok/get-trending-feed); [pricing](https://scrapecreators.com/)

### Inferences
- **Suggested monthly plan, about $5–10:**
  - (1) Each day, Discovery hashtag `trending_list` for US with 1DAY and 7DAY, then `video_list` (free).
  - (2) Each day, Discovery `cml/trending_list` for US with 1DAY and 7DAY. Store `rank_position` and `trending_history` (free).
  - (3) Each day, EnsembleData keyword search (country=us, period=1, sorting=1) seeded from the trending hashtags and keywords. That is about 40 units for about 800 posts with full stats ($0).
  - (4) On the Apify $5 free credit, fill in Discovery video IDs with nextgensda or clockworks, and run khadinakbar US charts weekly.
  - (5) Optionally, a Starter-free benthepythondev US Explore pull of about 300 videos/week, about $3.6/month after 21 Dec.
- If Discovery approval is refused or slow: sounds fall back to khadinakbar charts weekly plus kizukidata/ScrapeBadger usage-ranked sounds; seeds fall back to hashtags and sounds pulled out of the EnsembleData results.

### Gaps
- Whether the EnsembleData Free Trial lasts indefinitely is not stated.
- Whether the Apify $5 credit can be used on PPE actors from other developers without limits; the pricing page is silent on this.

## Q3. Which sources give a reliable US field for filtering?

### Takeaway
Only official or chart sources filter by **market**: the Discovery API `country_code`, Chartmetric `code2` and the khadinakbar US charts. Among scrapers, clockworks' **`locationCreated`** and ScrapeCreators' per-item **`region`** are the only fields that describe each post. Every other "region/country" input is a proxy or catalogue setting, not where the creator is.

### Cited Findings
- Discovery: `country_code` (default US) on the hashtag and CML endpoints. Hashtags also carry `top_country_list` — [pkg.go.dev](https://pkg.go.dev/github.com/bububa/tiktok-business/model/discovery)
- clockworks output has `locationCreated` and `isAd` — [clockworks](https://apify.com/clockworks/tiktok-scraper)
- ScrapeCreators: the `region` param is the proxy country and "not where posts were created", but each item and its author carry a `region` field — [ScrapeCreators](https://docs.scrapecreators.com/v1/tiktok/get-trending-feed)
- EnsembleData `country` param on keyword search; the docs do not say what it means — [docs](https://ensembledata.com/apis/docs)
- apidojo has a `location` input but no `locationCreated` output. nextgensda's `region` is a "catalogue filter". benthepythondev reads the feed "through an address in the chosen country" — [apidojo](https://apify.com/apidojo/tiktok-scraper-api); [nextgensda](https://apify.com/nextgensda/tiktok-scraper); [benthepythondev](https://apify.com/benthepythondev/tiktok-trending-videos-scraper)
- Chartmetric `code2` defaults to US — [Chartmetric](https://apidocs.chartmetric.com/reference/tag/charts/get/api/charts/tiktok/tracks/chart_type)

### Inferences
- Store a `us_signal` that says where the US tag came from: market (Discovery/Chartmetric), feed (proxy, Explore US) or post (`locationCreated`/`region`=US). Filter strictly only on the market and post sources.

### Gaps
- Whether the EnsembleData `country` param filters posts by where they were created or only by proxy.

## Q4. What legal and ToS points affect storing this data?

### Takeaway
The US TikTok terms (updated 15 July 2026, now under "TikTok USDS Joint Venture") forbid automated extraction unless TikTok approves it in writing. Official API data is the defensible core. CML preview URLs expire after 6 h. I could not verify any vendor's terms on keeping data.

### Cited Findings
- §3.4 forbids users to "scrape, crawl, export or otherwise extract any data or content in any form, for any purpose… from the Platform using any automated system or software, including automated 'bots'… except as approved in writing by TikTok USDS Joint Venture". It also forbids use "for commercial purposes unless permitted by TikTok USDS Joint Venture or the user". §3.5 says TikTok or rights holders keep all rights in content, music and sounds. The Commercial Music Library Terms apply to commercial entities. Last updated **July 15, 2026** — [TikTok US Terms](https://www.tiktok.com/legal/page/us/terms-of-service/en)
- CML `preview_url` is valid for 6 hours, and `embed_url` stops working when a video is private or friends-only — [pkg.go.dev](https://pkg.go.dev/github.com/bububa/tiktok-business/model/discovery)
- Songs disappear when licensing agreements lapse (UMG in 2024, for example) — [Billboard](https://www.billboard.com/business/streaming/tiktok-most-popular-songs-gone-after-umg-clash-1235599919/); [Layerhouse](https://www.layerhouse.io/blog/tiktok-music-licensing-2026)
- TikTok's Research API is limited to qualifying academic institutions and has no trending feed (third-party summary) — [ScrapeBadger blog](https://scrapebadger.com/blog/tiktok-scraping-apis-in-2026-the-complete-deep-guide)

### Inferences
- Store IDs, metrics and metadata. Do not store media files or long-lived CDN, preview or audio URLs. Refetch previews when needed. Re-check `isCommerceMusic`/`hasCommerceRight` before any commercial use, because licensing changes.

### Gaps
- Discovery API developer terms on retention, and the ToS of EnsembleData, ScrapeCreators, Apify actors and Bright Data on keeping data. None were fetched.

## Q5. How would a C# backend call these sources?

### Takeaway
All three vendors are plain REST and easy to call with `HttpClient`. Apify has an official .NET client that is labelled experimental and AI-generated. EnsembleData and ScrapeCreators have no .NET SDK.

### Cited Findings
- Apify sync endpoint: `POST https://api.apify.com/v2/actors/{username~actorName}/run-sync-get-dataset-items` (tilde, not slash). The JSON body becomes the actor INPUT. Query params: `timeout`, `memory`, `maxItems` (caps what you are charged on pay-per-result actors), `format`, `clean`, `limit`, `offset`. Success is **HTTP 201**. Runs over **300 s return 408 `run-timeout-exceeded`**, and for longer runs the docs point to the async Run Actor endpoint. Pagination comes in `X-Apify-Pagination-*` headers — [Apify API docs](https://docs.apify.com/api/v2/act-run-sync-get-dataset-items-post)
- NuGet packages: `Apify`, described as "Official, experimental (AI-generated and AI-maintained) Apify API client for .NET" (`new ApifyClient(apiKey)`), plus the third-party `Apify.Client`, `ForeverTools.Apify` and `CliqtoMedia.Apify` — [NuGet Apify](https://www.nuget.org/packages/Apify/); [Apify.Client](https://www.nuget.org/packages/Apify.Client)
- EnsembleData: `GET https://ensembledata.com/apis/tt/keyword/search?name=..&period=1&sorting=1&country=us&cursor=0&token=XXXX`. SDKs exist only for Python and JS — [docs](https://ensembledata.com/apis/docs)
- ScrapeCreators: `GET https://api.scrapecreators.com/v1/tiktok/get-trending-feed?region=US` with header `x-api-key` — [docs](https://docs.scrapecreators.com/v1/tiktok/get-trending-feed)
- Example Apify inputs (field names taken from the actor pages):
  - benthepythondev: `{"countries":["US"],"categories":["All","Comedy","Food"],"maxVideosPerFeed":100}`
  - khadinakbar: `{"trendingCharts":["top50","viral50"],"region":"US","outputMode":"sounds","chartHistory":true,"maxVideosPerSound":0}`
  - nextgensda: `{"videos":["https://www.tiktok.com/@x/video/ID"],"region":"US","maxItems":100}` (I inferred the `videos` value format from the field name only)

### Inferences
- The Apify docs path says `/v2/actors/`, while older clients use `/v2/acts/`. Test both. Apify usually accepts `Authorization: Bearer <token>`, but that page did not say so.
- In C#, set `HttpClient.Timeout` above 300 s, or use async runs (start the run, poll it, then read the dataset).

### Gaps
- The Apify auth header method was not confirmed on the fetched page. The maintenance status of the official NuGet `Apify` package was not checked.
