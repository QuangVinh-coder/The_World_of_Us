# ART BIBLE (v0.1 Foundation Framework) — Anime-Inspired Stylized Fantasy 3D

> **Document Status:** `OWNER_APPROVED` Direction / `UNVERIFIED` Empirical Budgets (`v0.1`).
> **Important Constraint (`D114`, `D116`):** Numerical polygon budgets, LOD thresholds, exact character proportions in meters, master color swatches, and URP shadow/post-processing costs are intentionally **NOT** fabricated in `v0.1`. They remain `UNVERIFIED` until measured on the **World-Identity Art Benchmark Scene** on the locked `4096 MiB` VRAM target hardware and approved by the Owner at `[STOP-ART-REVIEW]`.

---

## 1. Visual Identity & Aesthetic Principles (`D114`, `D115`, `D72`)

- **Approved Direction:** **Anime-Inspired Stylized Fantasy 3D** (`D114`) set in an original pre-industrial fantasy world where rule-bound magic coexists with everyday community life, craftsmanship, and wilderness adventure (`D61`, `D62`, `D72`).
- **Principle-Only Reference Synthesis (Zero Asset or IP Imitation):**
  - **Lived-In World & Community Warmth (Reference Principle: *Palia*):** Welcoming architectural proportions, readable wood/stone/plaster material grouping, cozy habitable spaces, harmonious value/saturation control, and a strong sense of belonging in settlements.
  - **Character Appeal, Arcane Clarity & Wonder (Reference Principle: *Genshin Impact*):** Clean anime-inspired facial/silhouette readability at third-person camera distances (`D75`), crisp stylized shading transitions, legible magical and combat visual effects against natural backdrops, and evocative frontier vistas.
- **Originality & Anti-Plagiarism Mandate (`D115`, `D121`):**
  - **Strictly Forbidden:** Copying character designs, recognizable costumes, signature architectural silhouettes, emblems, UI layouts, shaders, audio, or copyrighted assets from *Palia*, *Genshin Impact*, or any external IP.
  - **GenAI Prompt Ban:** Franchise titles (*"Palia"*, *"Genshin Impact"*, etc.) and copyrighted screenshots/artwork must **NEVER** appear in text or image inputs passed to Cloud Generative AI tools (`genai-3d-mcp`). Prompts must describe original shapes, materials, and proportions defined by this project.

---

## 2. Hardware Ceiling & Unity 6 URP Rendering Baseline (`D116`)

1. **Locked Development & Target Hardware (`LOCKED` / `VERIFIED`):**
   - **GPU Constraint:** NVIDIA GeForce RTX 3050 Laptop with **`4096 MiB` Dedicated VRAM** (paired with Intel Core i7-12700H, 32 GiB RAM, and Intel Iris Xe iGPU for IDE/2D tool offload).
   - **Initial Benchmark Target (`PROPOSAL` / `UNVERIFIED`):** `1920 x 1080` resolution, `60 FPS` (`~16.67 ms` frame budget), keeping total Dedicated VRAM below **`~3.5 GiB`** on Standalone Builds to preserve safety headroom.
2. **Rendering Pipeline Status (`CF-01` Resolution):**
   - **Engine & Pipeline (`LOCKED` / `VERIFIED`):** Unity `6000.0.74f1`, Universal Render Pipeline (`URP 17.0.4`), Linear Color Space, native Unity 6 **RenderGraph** (`Compatibility Mode = OFF`). Unreal Engine 5 and Unity HDRP are prohibited.
   - **Detailed URP Graphics Settings (`OWNER_APPROVED` / `UNVERIFIED`):** Forward+ Rendering, HDR, Depth Texture, Opaque Texture, SSAO, Neutral Tonemapping, Bloom, and current `2048` shadow/cookie atlases in `PC_RPAsset.asset` must be empirically profiled in the Benchmark Scene and tuned if VRAM or GPU frame time exceeds budget.
3. **Texture, Material & Reuse Discipline (`D118`):**
   - **Resolution Caps:** Maximum working local texture resolution is **`2048 x 2048`**; prioritize **`512 x 512`** or **`1024 x 1024`** for modular trims, props, foliage, and VFX masks. Enable compression, mipmaps, and streaming where appropriate.
   - **Color vs. Data Separation:** Tag `BaseColor` and `Emission` as **sRGB**; tag `Normal` (**OpenGL `+Y`** convention), `Roughness/Smoothness`, `Metallic`, `AmbientOcclusion`, `Flowmap`, and `PackedMask` textures as **Linear**. Never assume URP Lit uses HDRP's `MaskMap` layout; custom channel packing (`R = Metallic`, `G = Ambient Occlusion`, `B = Detail/Mask`, `A = Smoothness`) is permitted only when paired with a verified URP HLSL/ShaderGraph template reading those exact channels.
   - **Modular Reuse (`D118`):** Prioritize trim sheets, shared stylized master materials, modular architectural kits, and retargetable animations so visual richness scales without linear VRAM growth.

---

## 3. Multi-MCP Production Pipeline, AI Quarantine & Licensing (`D117`, `D120`, `D121`)

- **DCC & Toolchain Foundation:** Blender `4.5.4 LTS` (`LOCKED` to 4.5 LTS branch) coordinated with the 4-server Multi-MCP Suite (`3d-qa-inspector-mcp`, `blender-antigravity-mcp`, `genai-3d-mcp`, `unity-antigravity-mcp` v2) plus optional CPU/iGPU-friendly 2D/procedural helpers (Krita, Material Maker, RenderDoc installed just-in-time). No heavy local generative AI models (`Hunyuan3D`, `TRELLIS`, `Flux`) may be installed locally.
- **Cloud GenAI Quarantine (`D120`):** Cloud 3D/texture generation (`Tripo`, `Meshy`, `Rodin`, `Hunyuan3D Cloud`) requires prior Owner budget/provider approval. **Raw Cloud-generated meshes are strictly banned from Unity production `Assets/`.** Every AI-assisted source asset must pass: (1) Base Color delighting check (removing baked lighting/shadows), (2) clean retopology/UV unwrap in Blender `4.5 LTS`, (3) PBR/stylized material standardization, and (4) Inspector + Unity URP Visual QA.
- **Provenance & Commercial License Ledger (`D121`):** Every external or AI-assisted asset must record `sourceProvider`, `license`, `commercialUseVerified`, attribution requirements, and revision hash in its asset metadata per [`Contracts/asset_contract.json`](asset_contract.json). Never assume AI outputs carry unrestricted commercial rights without verifying the provider tier's current terms.

---

## 4. World-Identity Art Benchmark Scene & Visual QA Protocol (`D114`, §7.3)

Before authoring mass production assets or locking numerical Art Bible budgets, `Phase 2A` must construct and evaluate one compact **World-Identity Art Benchmark Scene (Diorama)**:

1. **Holistic World Representation (Profession-Neutral):**
   - Must express the game's core world identity—an inviting lived-in community/architectural corner transitioning naturally into stylized fantasy nature—**without** defaulting to any single profession's workshop (such as a blacksmith forge).
2. **Nine Mandatory Benchmark Components:**
   - **(1) Character** (stylized proportions, face/hair/clothing shading at 3rd-person camera framing),
   - **(2) Architectural Structure** (modular pre-industrial + subtle arcane lived-in building elements),
   - **(3) Natural Environment** (stylized terrain, foliage, rocks, sky/horizon),
   - **(4) Equipment & Everyday/Adventure Tools**,
   - **(5) Stylized Materials** (wood, stone, fabric, metal, foliage response),
   - **(6) Consistent Lighting & Post-Processing** (Exposure, Neutral/ACES Tonemapping, subtle Bloom),
   - **(7) Representative Visual Effects** (ambient arcane/environmental + action readability),
   - **(8) Foundational Animation & Deformation**,
   - **(9) Empirical Hardware & Production Metrics** (Standalone & Editor `1920x1080` FPS, CPU/GPU frame time, Dedicated VRAM `< 3.5 GiB`, Draw Calls, SetPass, Overdraw, asset creation hours, and kit reusability).
3. **Closed-Loop Unity Visual QA & `[STOP-ART-REVIEW]`:**
   - All final visual evidence (6-view Contact Sheets, Wireframes, UV Checkers, `>= 8`-frame VFX Filmstrips) must be verified inside **Unity 6 URP** under standardized Look-Development / Benchmark lighting, then presented to the Owner at **`[STOP-ART-REVIEW]`** to lock `v1.0` Art Bible budgets.

---

## 5. Pending Parameters (`UNVERIFIED` Until Benchmark Sign-Off)

| Parameter Group | Current Status | Unlock Condition |
|---|---|---|
| Blender `4.5.4 LTS` -> Unity `6000.0.74f1` URP `17.0.4` RenderGraph/SRP Batcher Pipeline & Baseline Diorama RTX 3050 Profiling (`144.0 FPS`, `2.78 ms` GPU, `0.146 GiB` VRAM) | `VERIFIED` *(Technical Pipeline Only — Phase 2A)* | Proven on untouched `PC_RPAsset.asset` (`1920x1080` Standalone); re-profile automatically as hero/environment art complexity scales in Phase 3–4. |
| Character, Prop, Architecture & VFX Production Polycount / LOD Budgets | `UNVERIFIED` *(Art Lock Deferred to Phase 3–4)* | Finalized after hero/environment visual elevation (GenAI/sculpt/texture pipeline) + Owner `[STOP-ART-REVIEW]` for `v1.0`. |
| Hero Character Visual Quality, Facial/Anatomy Proportions & Silhouette Ratios | `UNVERIFIED` *(Art Lock Deferred to Phase 3–4)* | Elevated in Phase 3–4 production quality pass + `[STOP-ART-REVIEW]`. |
| Master Color Palette, Value Ranges & Final Stylized Shader Spec | `UNVERIFIED` *(Art Lock Deferred to Phase 3–4)* | Final Look-Development pass in Phase 3–4 + `[STOP-ART-REVIEW]`. |
| Production-Density URP Shadow Atlas, Cascade & SSAO Cost on RTX 3050 | `UNVERIFIED` *(Baseline Diorama Verified; Full-Scene Pending)* | Re-profiled on Phase 4 Vertical Slice Standalone Build (`D116`). |
