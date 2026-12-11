# Hook & Style Extraction for TikTok US Short-Form Videos (pipeline, taxonomy, cost, C# feasibility) — research notes, Dec 2026

> NOTE: Plan mode was active for this session, so these notes were written here instead of the requested path
> `/private/tmp/claude-501/s/908911137211/scratchpad/research_notes/Kiến trúc kho trend TikTok US/hook_style_extraction.md`.
> Copy this file there verbatim.

## Q1. What hook taxonomy and "style" dimensions should seed the dictionary?

### Takeaway
No canonical academic hook taxonomy exists. TikTok's guidance says the first ~3 s matter, and its "63% of top-CTR ads deliver the key message or product in the first 3 s" stat is widely quoted, but I only saw it secondhand. Marketing blogs name about 10–15 recurring hook patterns. Academic work names the visual and style features that predict virality (on-screen text, close/medium shot scale, second-person POV, creator size). So seed the dictionary with a hand-built taxonomy and grow it through clustering (Q5).

### Cited Findings
- TikTok creative guidance for auction ads, as quoted by third parties: "over 63% of the videos with the highest click-through rates highlight their key message or product within the first three seconds". Secondary sources word it two ways ("key message/product" vs "hook their audience"). I could not open TikTok's original PDF: the Creative Codes PDF is image-only. — [heyorca (cites TikTok for Business)](https://heyorca.com/blog/best-tiktok-hooks); [TikTok Creative Codes PDF (image-only)](https://ads.tiktok.com/business/library/Creative_Codes_ENG.pdf); [TikTok SMB Agency Creative Playbook Aug 2023](https://www.tiktok.com/business/library/SMB_Agency_Creative_All_In_One_Playbook_Aug_2023.pdf)
- A TikTok playbook frames the hook as the first 3–6 s. Other TikTok for Business material says to introduce the content proposition in the first 3 s for recall/awareness. This comes from the search-result summary; I did not read the PDF text. — [TikTok SMB Creative Playbook](https://www.tiktok.com/business/library/SMB_Agency_Creative_All_In_One_Playbook_Aug_2023.pdf); [stackmatix 2026 summary](https://stackmatix.com/blog/tiktok-creative-best-practices-2026)
- Academic "hooking period" precedent: "Decoding the Hook" (Zhang, Zhang, Hill, Awadelkarim; arXiv, Feb 25 2026) treats the first 3 s as the hooking period. It uses multimodal LLMs on sampled frames (uniform random vs keyframe selection), plus audio attributes and targeting data, then distils the MLLM descriptions into topics with BERTopic. Hook features correlate with ad performance (e.g., conversion per investment). The abstract gives no taxonomy and no numbers. — [arXiv 2602.22299](https://arxiv.org/abs/2602.22299)
- TikTok virality study ("Slapping Cats…", 2021): 400 hand-labelled videos (top-10 vs bottom-10 by likes for each of 20 hashtags). Logistic regression reached AUC 0.93. Top features:
  - Popular creator: 90% of viral vs 24% of non-viral.
  - Shot scale: long shots in 1% of viral vs 17% of non-viral.
  - On-screen text: 67% of viral vs 30% of non-viral.
  - Second-person POV: 70% vs 60%.
  - Emotion and hashtag stuffing had little effect.
  - Codebook dimensions worth reusing: subject type (object/character/scene/screen recording), shot scale, POV (1st/2nd/3rd person), text present, emotion, style (duet, cringe, challenge).
  — [arXiv 2111.02452 (ar5iv)](https://ar5iv.labs.arxiv.org/html/2111.02452)
- Other datasets:
  - TikTok viral-dance dataset: 4,292 videos, 8 categories. — [arXiv 2111.03819](https://arxiv.org/pdf/2111.03819)
  - Rubric-based VLM framework on 11,000 curated YouTube Shorts (edutainment). — [arXiv 2512.21402](https://arxiv.org/html/2512.21402v1)
  - Short-video popularity prediction on views/likes/comments/shares. — [arXiv 2501.01422](https://arxiv.org/html/2501.01422v1)
  - I saw these only through search summaries.
- Hook formulas from practitioners (OpusClip, Nov 2025):
  - Bold Statement ("Most creators are killing their reach with captions")
  - Question (specific, not yes/no)
  - Pattern Interrupt (unexpected visual, sound or movement)
  - Proof-First (show the result in the first 2 s, then tease the how)
  - Retention claim: videos with >65% 3-second retention get "4–7× more impressions". This is the author's own analysis, not independent data.
  — [OpusClip blog](https://www.opus.pro/blog/tiktok-hook-formulas)
- Hook types from practitioners (HeyOrca, Dec 2025):
  - Call-out ("If you're [audience], stop scrolling!")
  - "The BEST way to [action]"
  - Put-your-phone-down (visual)
  - Consequence reveal ("THIS is what happens when [action]")
  - Mini-microphone (street-interview credibility)
  - Slide the product into frame
  - Pull the product from the screen (editing trick)
  - Listicle ("5 restaurants that…")
  - Multitask opener
  - Curiosity question ("Did you know [fact]?")
  — [HeyOrca](https://heyorca.com/blog/best-tiktok-hooks)
- Some third-party ad guides say that showing the product outcome in the first 2 s beats setup-led openings, and attribute this to TikTok creative-effectiveness research. I could not verify the attribution. — [agrowth.io](https://agrowth.io/blogs/tiktok-ads/tiktok-ads-hook)

### Inferences
- Proposed starter taxonomy. Give each video a primary hook plus secondary hooks, because hooks combine.
  - **Verbal hooks:** question, bold claim/hot take (controversial), curiosity gap/open loop, call-out/"stop scrolling" (audience targeting), POV ("POV: you…"), how-to/tutorial promise ("how to X in Y"), list/number, storytime ("so this happened…"), proof-first/result-first, consequence reveal ("this is what happens when…"), myth-bust/"you're doing X wrong", challenge/test ("I tried X for 30 days").
  - **Visual hooks:** before/after or transformation, visual pattern interrupt (motion, object entering frame, unusual angle), product slide-in/reveal, ASMR/sensory close-up, reaction face, text-overlay-only hook.
  - **Audio/trend hooks:** trending sound/lip-sync/meme format, duet/stitch reaction to another video.
- Style dimensions to extract:
  - **Format:** talking head, voiceover + B-roll, green screen, duet, stitch, photo slideshow/carousel, skit/sketch, ASMR, tutorial/demo, vlog/day-in-life, screen recording, lip-sync/dance, interview/street.
  - **Pacing:** cuts per second over the first 3 s and over the full video.
  - **Text:** on-screen text present in the first frame (yes/no), plus the text itself.
  - **Captions:** burned-in captions (yes/no).
  - **Framing:** shot scale (close/medium/long), face present in frame 0, POV (1st/2nd/3rd person).
  - **Audio:** music use (trending/commercial track vs original sound vs voice-only), speech ratio.
  - **Length:** duration bucket.
  - **Emotion/tone.**
  - **CTA:** present, and its type.
  - **Product/category.**
- The text, shot-scale and POV findings come from a small 2021 sample. Use them as feature *candidates*, not settled predictors. Creator size dominated that study, so control for follower count when scoring hooks.

### Gaps
- I could not read the original TikTok PDFs, which are image-only, so the 63% stat is cited only through secondary sources. No primary TikTok 2025–2026 stat on 3-second view rate turned up.
- No peer-reviewed, TikTok-specific hook taxonomy was found. The Decoding-the-Hook taxonomy and results are behind the full PDF, which I did not read.

## Q2. How to extract features from the first ~3 seconds (ffmpeg, cut detection, ASR, OCR, audio)?

### Takeaway
ffmpeg covers trimming, frame sampling and basic cut detection with no Python. PySceneDetect's AdaptiveDetector is the practical CPU baseline. TransNetV2 is more accurate but needs a GPU or ONNX. faster-whisper is the fastest Python ASR. Whisper.net (whisper.cpp bindings) gives native .NET ASR with CUDA/CoreML/OpenVINO/Vulkan backends. For on-screen text, sending the 3–6 frames to Claude (which you do anyway) is cheaper in engineering effort than running a separate OCR stack.

### Cited Findings
- **ffmpeg** has a `scdet` scene-change filter (§11.227), a `thumbnail` filter (§11.258), and a `select` filter that can use the `scene` variable (§20.17). I confirmed only the table of contents; the full page was too long to read the option defaults. — [FFmpeg filters doc](https://ffmpeg.org/ffmpeg-filters.html)
- **PySceneDetect** official benchmark (defaults, frame-exact):
  - On the AutoShot dataset, which is short-form-like: AdaptiveDetector F1 73.86 (R 70.59 / P 77.46) at 3.52 s/video; ContentDetector F1 69.26 at 4.80 s/video; HashDetector 64.84; HistogramDetector 57.82.
  - On BBC: AdaptiveDetector F1 91.59.
  — [PySceneDetect benchmark README](https://raw.githubusercontent.com/Breakthrough/PySceneDetect/main/benchmark/README.md)
- **TransNetV2 vs PySceneDetect:**
  - NVIDIA Cosmos: TransNetV2 F1 0.967 vs PySceneDetect 0.889 on BBC, and better on difficult transitions. — [arXiv 2501.03575](https://arxiv.org/pdf/2501.03575)
  - CineTrans manual check on 200 videos: 87.0% vs 65.5% accuracy. PySceneDetect is CPU-only and more efficient. — [arXiv 2508.11484](https://arxiv.org/pdf/2508.11484)
  - The TransNetV2 PyTorch port recommends CUDA and warns that Apple MPS can give inconsistent results. — [transnetv2-pytorch on PyPI](https://pypi.org/project/transnetv2-pytorch/)
  - AutoShot is a short-video SBD dataset/model paper. — [arXiv 2304.06116](https://arxiv.org/pdf/2304.06116)
- **faster-whisper** README benchmark, 13 min of audio:
  - GPU (RTX 3070 Ti), large-v2 fp16: openai/whisper 2m23s; whisper.cpp 1m05s; faster-whisper 1m03s; faster-whisper batched (bs=8) 17s.
  - CPU (i7-12700K, 8 threads), small model: openai/whisper 6m58s; whisper.cpp 2m05s; whisper.cpp + OpenVINO 1m45s; faster-whisper int8 batched 51s.
  - Features: `word_timestamps=True` (segment.words carry start/end), Silero VAD via `vad_filter=True` (removes only silences >2 s by default, tunable), `BatchedInferencePipeline`, distil-large-v3 support (use `language="en"`, `condition_on_previous_text=False`).
  — [faster-whisper GitHub](https://github.com/SYSTRAN/faster-whisper)
- **Whisper.net** (.NET bindings for whisper.cpp):
  - NuGet packages: `Whisper.net` plus runtimes `Whisper.net.Runtime` (CPU), `.NoAvx`, `.Cuda` (CUDA 13), `.Cuda12`, `.CoreML`, `.OpenVino`, `.Vulkan`, and `Whisper.net.AllRuntimes`. It also supports NVIDIA Parakeet runtimes.
  - CPU runtime runs on Windows/Linux/macOS (x64/ARM64), mobile and WASM. CUDA builds are Windows/Linux x64; CoreML is macOS/iOS.
  - `WithLanguage("auto")` for language detection. Segments expose Start/End, and tokens are `WhisperToken`. Token timestamps are a Whisper (not Parakeet) feature.
  - Version 1.9.1 appears in the install docs.
  — [Whisper.net GitHub](https://github.com/sandrohanea/whisper.net)
- **whisper.cpp** CLI exposes `-wt` (word timestamp probability threshold) and `-sow` (split on word). Whisper's native timestamps are roughly segment-level, about 1 s accurate. Word timestamps come from heuristics or alignment, which whisper-timestamped calls not robust. — [whisper.cpp README mirror](https://huggingface.co/spaces/natasa365/whisper.cpp/blob/328702af7ee57a9473c3430e2e8e36d09e7bed31/README.md); [whisper-timestamped](https://github.com/linto-ai/whisper-timestamped)

### Inferences
- **Recommended extraction**, per downloaded MP4, all via the ffmpeg CLI:
  1. `ffprobe` for duration, fps and resolution.
  2. Extract audio for 0–10 s (or the full clip, since TikToks are short) as 16 kHz mono WAV for ASR.
  3. Extract 6 frames at t = 0.0, 0.5, 1.0, 1.5, 2.0 and 3.0 s, plus one mid-video frame and the cover. Downscale to about 504×896 JPEG (see cost math in Q3).
  4. Run `scdet` (or `select='gt(scene,X)'` + `showinfo`) on the first 3 s and on the full clip. Count cuts to get cuts/sec.
- Cut-detection accuracy on short-form content is mediocre even for the best PySceneDetect detector (F1 ~0.74 on AutoShot). Treat cuts/sec as a bucketed feature (static / slow / medium / fast), not an exact count. Upgrade to TransNetV2 (Python, or ONNX in C#) only if pacing turns out to matter in analysis.
- **ASR:**
  - English-dominant US content: Whisper small.en/medium.en or distil-large-v3 is enough. The hook is the first ~3 s of speech, so segment-level timestamps plus "first N words" usually suffice. Word-level precision is nice-to-have.
  - Speech-vs-music ratio: VAD speech duration ÷ clip duration is a cheap proxy. Low speech ratio plus a non-"original sound" music ID means a music-led video.
- **OCR:** let Claude read the overlay text from the same frames you send for classification, and ask for the verbatim `on_screen_text` field. Add Tesseract or PaddleOCR only if you need text from frames you don't send to Claude. Apple Vision is macOS-only and a poor fit for a Linux/Windows C# server.
- **BPM/tempo:** librosa or essentia (Python) for music-led videos only. This is low priority, because the sound ID from metadata already identifies the track.

### Gaps
- I did not verify the `scdet` default threshold and metadata keys, or the exact Whisper.net word-timestamp API (e.g., a `WithTokenTimestamps` builder option). The README I fetched didn't show them; check the repo source.
- No fresh head-to-head throughput numbers exist for TransNetV2 vs PySceneDetect on short-form vertical video.
- I did not compare Tesseract, PaddleOCR and Claude on stylised TikTok text overlays; no source found.

## Q3. How to classify with Claude, and what does it cost per video?

### Takeaway
Use Claude Haiku 5.5 (`claude-haiku-5-5`, $0.10/$0.50 per MTok for prompts ≤100K tokens) through the Message Batches API (−50%). Send downscaled frames, transcript, caption and metadata, and get JSON back via structured outputs (`output_config.format`). Estimated cost is about $0.43–$0.90 per 1,000 videos with 6 frames at ~504×896. LLM spend is negligible next to download, storage and GPU ASR.

### Cited Findings
- **Current models and prices.** Source: Anthropic model table, cached 2026-11-03 in the Claude API skill; recheck the live pricing page.
  - Haiku 5.5 `claude-haiku-5-5`: $0.10 in / $0.50 out per MTok up to 100K-token prompts, $0.50/$2.50 above. 1M context, 128K output.
  - Sonnet 5.5 `claude-sonnet-5-5`: $2/$10.
  - Opus 5.5 `claude-opus-5-5`: $4/$20.
  - Haiku 4.5 (previous gen): $1/$5.
  - Haiku 5.5's newer tokenizer counts the same text as ~30% more tokens than Haiku 4.5.
  — [Anthropic pricing](https://platform.claude.com/docs/en/about-claude/pricing.md); [Models overview](https://platform.claude.com/docs/en/about-claude/models/overview.md)
- **Haiku 5.5 behaviour notes:**
  - Adaptive thinking is on by default, with effort default `medium`.
  - `thinking: {type:"disabled"}` is accepted at effort `high` or below.
  - `budget_tokens`, non-default sampling params (temperature etc. are rejected on API version 2026-10-21) and assistant prefill return 400.
  - Refusals have no server-side fallback on Haiku 5.5.
  — [Models overview](https://platform.claude.com/docs/en/about-claude/models/overview.md) (as summarised in Anthropic's Claude API skill docs)
- **Vision token cost.** An image costs `ceil(w/28) × ceil(h/28)` visual tokens. Claude 4.7-and-later models (Haiku 5.5 included) use the high-res tier: max 2576 px long edge / 4784 visual tokens. Older models are capped at 1568 px / 1568 tokens. Images over the limits are downscaled. — [Vision docs](https://platform.claude.com/docs/en/build-with-claude/vision.md)
- **Message Batches:** asynchronous at 50% of standard price. `POST /v1/messages/batches`; poll until `processing_status == "ended"`, then stream results. Results arrive in any order, so key them by `custom_id`. The C# SDK exposes `client.Messages.Batches.Create(...)`. — [Batch processing docs](https://platform.claude.com/docs/en/build-with-claude/batch-processing.md)
- **Prompt caching:**
  - Cache writes cost 1.25× base input (5-min TTL) or 2× (1-hour TTL). Reads are ~0.1× base input.
  - Minimum cacheable prefix is 512 tokens on the 5.x models including Haiku 5.5 (verify on the docs).
  - Render order is tools → system → messages, so put the frozen taxonomy/system prompt first.
  — [Prompt caching docs](https://platform.claude.com/docs/en/build-with-claude/prompt-caching.md)
- **Structured outputs:** use `output_config: {format: {...}}` (the old `output_format` is deprecated), or strict tools (`strict: true`, schema with `additionalProperties:false`). Forced `tool_choice` (`any`/`tool`) returns 400 on Opus 5.5 / Sonnet 5.5, so use structured outputs for synthesis calls on those models. — [Structured outputs / tool use docs](https://platform.claude.com/docs/en/build-with-claude/structured-outputs)
- **Ad-industry precedent:** MLLM description of the first 3 s, with keyframe vs uniform sampling compared. — [arXiv 2602.22299](https://arxiv.org/abs/2602.22299)

### Inferences
- **Token math for a 1080×1920 TikTok frame:**
  - Sent unresized: 39×69 = **2,691 tokens**. That is under the 4784 cap, so it is not auto-downscaled and stays expensive.
  - Downscaled to 504×896: 18×32 = **576 tokens**.
  - Downscaled to 360×640: 13×23 = **299 tokens**. Overlay text may become hard to read at this size.
  - Recommendation: ~504×896 for frames 0–3 s.
- **Per-video Haiku 5.5 request (estimate):**
  - Input: system prompt + taxonomy + JSON schema ~2,000 tokens (cacheable), 6 frames × 576 = 3,456, transcript ~300, caption/hashtags/sound/metadata ~250. Total **≈6,000 input tokens**.
  - Output: JSON ~300–500 tokens. Run thinking at `low` effort or disabled, so thinking tokens (billed as output) don't multiply cost.
  - **Standard:** 6,000 × $0.10/M + 500 × $0.50/M ≈ **$0.00085/video → ~$0.85 per 1,000**.
  - **Batch (−50%):** **~$0.43 per 1,000**.
  - Full-resolution frames (~16K image tokens) would be ~$1.85 per 1,000 standard (~$0.93 batch).
  - Prompt caching saves under 20% here, because most input is unique per video (images). It is still worth enabling. Whether cache hits occur inside batches is not guaranteed; treat it as best-effort.
- **Prompt design:**
  - Put images first, labelled "Frame @0.0s … @3.0s", then a text block with transcript (timestamped), caption, hashtags, sound name/author and "is_original_sound", duration, and the computed features (cuts/sec, speech_ratio).
  - The system prompt holds the taxonomy definitions with 1–2 examples each. Require "unknown/other" options and a confidence field.
- **Suggested JSON schema:**
  - Hook: `hook_type_primary` (enum), `hook_types_secondary[]`, `hook_text_verbatim` (spoken or on-screen text in 0–3 s), `hook_template` (generalised with [slots]), `hook_modality` (verbal / text-overlay / visual / audio).
  - Text: `on_screen_text_0_3s`, `has_burned_captions`.
  - Style: `format` (enum), `shot_scale`, `face_in_first_frame`, `pov`, `music_role` (trend_sound / background / none / original_voice), `emotion_tone`.
  - CTA: `cta_present`, `cta_type`.
  - Other: `product_category`, `is_ad_or_sponsored_signal`, `language`, `confidence`.
- **Model roles:** Haiku 5.5 for bulk; Sonnet 5.5 for cluster naming and template writing (Q5); Opus 5.5 only for periodic taxonomy review or audits. Sonnet/Opus synthesis over a few hundred clusters costs single-digit dollars.

### Gaps
- No published accuracy benchmark exists for Claude (any version) on hook-type classification. You need a hand-labelled set of ~200–300 videos to measure agreement.
- I did not confirm whether prompt-cache hits apply inside Message Batches for Haiku 5.5. Pricing was read from the skill's cached table (2026-11-03), not re-fetched live.

## Q4. What can metadata-only inference establish for the other ~90%?

### Takeaway
Caption, hashtags, sound metadata, duration and the cover image let you infer the *declared* hook and topic: text hooks in captions ("POV:", "storytime", "5 things…", questions), trend/sound participation, likely format (slideshow vs video, duet/stitch flags) and product category. They cannot reliably give spoken hooks, pacing, shot framing or on-screen text after frame 0. Send the cover image to Haiku as a low-res frame to recover some visual hook signal cheaply.

### Cited Findings
- Captions/hashtags carry limited signal: in the 2021 virality study, generic and trending hashtags (#fyp) had little effect, and recommendation-system features alone reached AUC 0.71 vs 0.81 for content features. — [arXiv 2111.02452](https://ar5iv.labs.arxiv.org/html/2111.02452)
- On-screen text was among the strongest content features (67% of viral videos vs 30% of non-viral). It is visible only in frames (cover or video), not in metadata. — [arXiv 2111.02452](https://ar5iv.labs.arxiv.org/html/2111.02452)

### Inferences
- **Inferable from metadata, with rough confidence:**
  - **High confidence:** sound type (original sound vs named commercial track), sound reuse count, duration bucket, slideshow/photo-mode vs video, duet/stitch (from metadata fields when present), language, explicit caption hooks ("POV", "storytime", "part 2", listicle numbers, questions), product/brand mentions and #ad/#sponsored.
  - **Medium confidence:** topic/category, emotional tone, tutorial intent.
  - **From the cover image:** face present, text overlay on the cover, shot scale, before/after split-screen. The cover is often creator-chosen and can differ from frame 0.
- **Not inferable:** spoken first line, cuts/sec, real frame-0 visual, whether the hook text matches what is said, voiceover vs talking head, and whether the trending sound is foreground lip-sync or background.
- **Cost:** a text + cover call with Haiku 5.5 is ~600 text tokens + 576 cover tokens in and ~150 out. That is ≈$0.00019/video standard → **~$0.19 per 1,000, or ~$0.10 batched**. Text-only is ~$0.07 per 1,000 batched.
- **Label provenance:** tag every label with `source = metadata | video` and keep a calibration table that compares metadata-only predictions with video-based labels on the top-10% subset. Use it to estimate per-field accuracy for the metadata-only 90%.

### Gaps
- No published study measures caption-only vs full-video hook-classification accuracy. You have to measure it on your own top-10% overlap.

## Q5. How to cluster hooks and build the dictionary (embeddings, pgvector, HDBSCAN/UMAP, LLM naming)?

### Takeaway
Embed the `hook_template` and `hook_text` strings, which are cheap text embeddings, and optionally frame-0 images. Store them in Postgres + pgvector. Cluster within each `hook_type_primary` with UMAP → HDBSCAN, which Decoding-the-Hook approximates with BERTopic. Have Sonnet 5.5 name each cluster and write a fill-in-the-blank template with 3–5 exemplar video links and trend stats.

### Cited Findings
- **Voyage AI pricing:**
  - voyage-4-lite $0.02/MTok, voyage-4 $0.06, voyage-4-large $0.12. The first 200M tokens are free for the voyage-4 family.
  - voyage-multimodal-3.5: text $0.12/MTok, images/video $0.60 per billion pixels (each video frame counts as an image). Each image is billed between 50K and 2M pixels ($0.00003–$0.0012). The first 150B pixels are free.
  — [Voyage pricing](https://docs.voyageai.com/docs/pricing)
- BERTopic-style topic distillation of MLLM descriptions of the hooking period has been used in ad research. — [arXiv 2602.22299](https://arxiv.org/abs/2602.22299)

### Inferences
- **Pipeline:**
  1. Text embeddings: voyage-4-lite or an open model (bge-m3 / nomic-embed), all 1024-d or less. Embedding 1,000 hooks × ~50 tokens costs ≈$0.001.
  2. Optional image embeddings of frame 0: voyage-multimodal-3.5 at 504×896 ≈ 0.45 MP/frame ≈ $0.00027/frame (~$0.27 per 1,000 videos per frame), or local SigLIP/CLIP for free.
  3. Store in pgvector with an HNSW index.
  4. Weekly job: UMAP (n_components 5–10, cosine) → HDBSCAN (min_cluster_size ~10–20), run per hook type and per week window.
  5. Keep noise points as "emerging/unclustered" candidates.
  6. For each cluster, send ~10–20 exemplars (hook_text, on-screen text, caption, format, metrics) to Sonnet 5.5 with structured output: `{name, description, template ("Nobody tells you this about [TOPIC]…"), slots, when_to_use, example_ids[], anti-examples}`.
  7. Track cluster centroids across weeks so a trend's growth is measurable.
- **Dictionary entry:** template, hook type, format/style tags, median velocity and engagement of its members, sound(s) commonly paired, 3–5 TikTok URLs (links, not rehosted media), first-seen/last-seen dates, and a trend score (Q6).
- **Cost:** Sonnet naming for ~200 clusters × ~3K tokens in / 500 out ≈ 600K in + 100K out ≈ $1.2 + $1.0 ≈ **$2.2 per run**.

### Gaps
- No source compared embedding models specifically on short hook phrases. I did not research pgvector, UMAP or HDBSCAN docs in this session; their parameters above are conventional defaults, not sourced recommendations.

## Q6. How to score trends (velocity, engagement, sound score, rank change)?

### Takeaway
No standard public formula exists. Build scores from repeated snapshots: view velocity normalised by video age, engagement rate, sound adoption (distinct US videos using a sound, and its growth), and rank deltas. Aggregate these to hook clusters.

### Cited Findings
- Creator popularity (10k+ followers) was the single strongest virality predictor in the 2021 TikTok study (90% of viral vs 24% of non-viral). That argues for normalising performance by creator size. — [arXiv 2111.02452](https://ar5iv.labs.arxiv.org/html/2111.02452)
- Third-party claim (not verified against TikTok): 3-second view rate is an early distribution signal. — [search summary of agrowth.io](https://agrowth.io/blogs/tiktok-ads/tiktok-ads-hook)

### Inferences
- **Video-level formulas:**
  - `velocity = (views_t2 − views_t1)/(hours between snapshots)`.
  - `age_adj_velocity = velocity / f(age_hours)`, e.g. compared against the median velocity of videos of the same age bucket.
  - `engagement_rate = (likes + comments + shares + saves)/views`, with shares and saves weighted higher.
  - `creator_lift = views / follower_count`, or log-ratio vs the creator's median.
- **Sound score:** `distinct_US_videos_using_sound` at t, its 24h/72h growth rate (Δcount/Δt), and the share of those videos in the top-velocity decile.
- **Rank change:** Δrank between snapshots in the trending list.
- **Hook-cluster trend score:** median `age_adj_velocity` × log(member count) × growth of member count week-over-week, with a recency decay.
- Use z-scores within each daily cohort so scores are comparable across days.

### Gaps
- I found no authoritative public source on TikTok's ranking signals or a published "trend score" formula. Snapshot cadence and TikTok data-access options (Research API eligibility, Creative Center trend endpoints) were outside this session and not verified.

## Q7. What are the legal constraints (storing transcripts/frames, redistribution, CML vs original sound)?

### Takeaway
TikTok's US Terms (TikTok USDS Joint Venture, updated July 15, 2026) prohibit automated scraping or extraction without written approval, and prohibit commercial use of other users' content unless permitted. Storing frames and transcripts for internal analysis carries contract (ToS) risk plus copyright risk. The safest product design publishes only derived data: labels, abstracted templates, metrics and links to the original TikTok. Business accounts must use the Commercial Music Library (CML) for commercial content, so "trending sound" advice for brands must be filtered to CML tracks.

### Cited Findings
- **TikTok US Terms of Service**, last updated July 15, 2026; the counterparty is "TikTok USDS Joint Venture":
  - §3.4 bars using automated means to "scrape, crawl, export or otherwise extract any data or content in any form, for any purpose, from the Platform" except as approved in writing.
  - §3.4 also bars using TikTok Content or other users' content "for commercial purposes unless permitted by TikTok USDS Joint Venture or the user, respectively".
  - §3.5: users own their content but license it to TikTok and, depending on settings, to other users "in accordance with the Terms".
  — [TikTok US Terms of Service](https://www.tiktok.com/legal/page/us/terms-of-service/en)
- **Meta v. Bright Data** (N.D. Cal., Jan 2024, Judge Chen): Meta's terms did not bar *logged-off* scraping of public data, because a logged-off scraper is not a "user" bound by them. This is a district-court ruling and not binding precedent. Reports that Meta then dismissed its remaining claim come from a party-affiliated post. — [TechCrunch](https://techcrunch.com/2024/01/24/court-rules-in-favor-of-a-web-scraper-bright-data-which-meta-had-used-and-then-sued); [MediaPost](https://www.mediapost.com/publications/article/392920/judge-sides-against-meta-in-battle-over-scraping-p.html); [Farella Braun + Martel](https://www.fbm.com/technology/publications/major-decision-affects-law-of-scraping-and-online-data-collection-meta-platforms-v-bright-data/)
- **Commercial Music Library:**
  - About 1 million pre-cleared tracks (TikTok help page, last updated July 2025).
  - Businesses cannot use the general music library for commercial purposes; CML covers organic posts (including duet/stitch/react), ads and branded content.
  - CML is licensed for use on TikTok only; one analysis quotes "Commercial Uses outside of TikTok are not permitted".
  — [TikTok Ads Help: About the CML](https://ads.tiktok.com/help/article/commercial-music-library); [Soundstripe TikTok licensing](https://www.soundstripe.com/blogs/tiktok-music-licensing-rules)
- A claimed April 26, 2025 effective date for TikTok's IP policy update and claims about personal-account restrictions could not be verified from TikTok pages. — [search summary; Soundstripe](https://www.soundstripe.com/blogs/tiktok-copyright)

### Inferences
- **Downloading MP4s for internal analysis** is the highest-risk step, under both the ToS (§3.4 automated extraction) and copyright (reproducing whole works).
- **Mitigations:**
  - Keep only the first ~3–10 s frames/audio needed for analysis, or delete media after feature extraction.
  - Keep derived features, short verbatim hook lines and abstracted templates rather than full transcripts or videos.
  - Never redistribute media; show TikTok links or official embeds instead.
  - Prefer an authorised data source (TikTok Research/Commercial APIs or licensed data vendors) where feasible.
  - Get counsel review: fair use for internal, transformative analysis is plausible but untested for this use, and the ToS issue is separate from copyright.
- **Sound recommendations:** in the dictionary, flag each sound as `original_sound` vs a named label track, and whether it is CML-available. Recommend non-CML trending tracks only to personal/creator accounts, never to brand accounts.

### Gaps
- I found no case law specific to TikTok scraping, or to storing transcripts of social videos for analytics. I did not research TikTok Research API terms or whether US commercial entities are eligible. There is no programmatic CML-membership lookup source; I did not verify whether the Creative Center/CML exposes one.

## Key question A: What is the recommended minimal pipeline, and what does it cost per 1,000 analyzed videos?

### Takeaway
The minimal pipeline is:
1. Metadata snapshots → velocity ranking.
2. Download top 5–10%.
3. ffmpeg: 6 frames over 0–3 s at ~504×896, plus 16 kHz audio and scdet cuts.
4. Whisper (Whisper.net in C#, or faster-whisper) transcript with timestamps.
5. One Haiku 5.5 Batch call per video with structured JSON (it also does the OCR).
6. Text embeddings into pgvector.
7. Weekly UMAP+HDBSCAN plus Sonnet 5.5 cluster naming into dictionary entries.

Variable API cost is roughly **$0.5–$1.5 per 1,000 analysed videos**, excluding download bandwidth, storage and compute.

### Cited Findings
- Haiku 5.5 $0.10/$0.50 per MTok, Batches −50%, image tokens = ceil(w/28)×ceil(h/28). — [Pricing](https://platform.claude.com/docs/en/about-claude/pricing.md); [Vision](https://platform.claude.com/docs/en/build-with-claude/vision.md); [Batches](https://platform.claude.com/docs/en/build-with-claude/batch-processing.md)
- faster-whisper batched large-v2 transcribes 13 min of audio in ~17 s on an RTX 3070 Ti; whisper.cpp small transcribes 13 min in ~2 min on an 8-thread CPU. — [faster-whisper](https://github.com/SYSTRAN/faster-whisper)
- PySceneDetect AdaptiveDetector takes ~3.5 s/video on AutoShot clips (CPU). — [PySceneDetect benchmark](https://raw.githubusercontent.com/Breakthrough/PySceneDetect/main/benchmark/README.md)
- Voyage voyage-4-lite costs $0.02/MTok, and multimodal images $0.60 per billion pixels. — [Voyage pricing](https://docs.voyageai.com/docs/pricing)

### Inferences
- **Cost per 1,000 videos (estimates):**

  | Step | Cost per 1,000 videos |
  |---|---|
  | Haiku 5.5 classification, batched | ~$0.43 (standard ~$0.85; full-res frames ~$0.93–$1.85) |
  | Text embeddings | ~$0.001, or $0 within the free tier / with a local model |
  | Optional frame-0 multimodal embedding | ~$0.27 |
  | Cluster naming with Sonnet 5.5 | ~$2 per weekly run (not per 1,000) |
  | Metadata-only pass for the other 90% | ~$0.10 per 1,000 batched (with cover image) |

- **Compute:** 1,000 videos × ~45 s average ≈ 12.5 h of audio. Using the README throughput ratios, batched faster-whisper large-v2 on a mid GPU needs ≈15–20 min, and whisper.cpp small on an 8-core CPU ≈2 h. Transcribing only the first 10 s cuts this ~4×.
- **Order of operations matters for cost.** Run cheap deterministic features first (ffprobe, scdet, VAD/speech ratio, ASR). Then make one consolidated LLM call per video, not separate OCR/ASR/classification calls. Batch everything nightly. Use Opus only for audits.
- **Quality loop:** hand-label ~200 videos, measure Haiku agreement per field, and escalate low-confidence items (e.g. confidence <0.6) to Sonnet 5.5. That costs ~20× more per call but applies to a small fraction of videos.

### Gaps
- Cloud GPU/CPU hourly prices, TikTok download bandwidth/proxy costs and storage costs were not researched.

## Key question B: Which steps can run natively in C#, and which need Python?

### Takeaway
Everything in the per-video hot path can be C#:
- ffmpeg via process or wrapper
- Whisper.net for ASR
- the official Anthropic C# SDK, including Batches
- pgvector via Npgsql
- Voyage via HTTP

Python is mainly needed for TransNetV2/PySceneDetect (optional), librosa/essentia BPM (optional), and UMAP/HDBSCAN/BERTopic clustering. That is best run as an offline batch job or sidecar.

### Cited Findings
- Whisper.net provides NuGet packages with CPU/CUDA/CoreML/OpenVINO/Vulkan runtimes for .NET, and supports Whisper and Parakeet models. — [Whisper.net](https://github.com/sandrohanea/whisper.net)
- The official Anthropic C# SDK is installed with `dotnet add package Anthropic`. It exposes Messages, Message Batches (`client.Messages.Batches.Create`), and Bedrock/Vertex/Foundry clients. — [Anthropic C# quickstart / SDK docs](https://platform.claude.com/docs/en/get-started)
- PySceneDetect and TransNetV2 are Python packages; TransNetV2 runs best on CUDA. — [PySceneDetect benchmark](https://raw.githubusercontent.com/Breakthrough/PySceneDetect/main/benchmark/README.md); [transnetv2-pytorch](https://pypi.org/project/transnetv2-pytorch/)
- faster-whisper is Python (CTranslate2). — [faster-whisper](https://github.com/SYSTRAN/faster-whisper)

### Inferences
- **C#-native, or C# plus a CLI binary:**
  - ffprobe/ffmpeg (Process.Start, or a wrapper such as FFMpegCore) for trimming, frames and `scdet`-based cuts/sec
  - Whisper.net ASR
  - image downscaling (ImageSharp/SkiaSharp)
  - Anthropic SDK calls and Batches
  - Voyage embeddings over REST
  - pgvector (Npgsql with the Pgvector .NET package)
  - velocity and trend scoring (SQL/LINQ)
  - Tesseract via .NET wrapper, or PaddleOCR via a .NET port (e.g. Sdcb.PaddleOCR), if separate OCR is ever needed
  - I did not verify these wrapper names in this session.
- **Python needed, or easiest in Python:**
  - TransNetV2 (possible to export to ONNX and run with ONNX Runtime in C#, but that is extra work)
  - PySceneDetect AdaptiveDetector
  - librosa/essentia BPM
  - UMAP + HDBSCAN / BERTopic (no mature .NET equivalents known)
  - faster-whisper, if you want its batched GPU speed over whisper.cpp
- **Recommended architecture:** a C# worker for ingest, extraction, ASR and LLM. A weekly Python job reads embeddings from pgvector, writes cluster IDs back, then C# calls Sonnet 5.5 to name the clusters.

### Gaps
- I did not verify .NET UMAP/HDBSCAN library maturity, or exact NuGet names for FFMpegCore, Pgvector, Tesseract and Sdcb.PaddleOCR. Whisper.net's word-level timestamp API is unconfirmed.
