# ART BIBLE (v0.2 Pre-Review Candidate) — Anime-Inspired Stylized Fantasy 3D

> **Document Status:** `OWNER_APPROVED` Direction / `UNVERIFIED` Final `v1.0` Budgets (Pending Blind Gate 2 & Owner `[STOP-ART-REVIEW]`).
> **Baseline Constraint (`D114`, `D116`):** Final production polygon ceilings, character proportion locks, master color swatches, and URP shadow/post-processing budgets advance to `v1.0` (`Art Freeze`) only after empirical verification on the **`4096 MiB` Dedicated VRAM** target hardware and explicit Owner sign-off at `[STOP-ART-REVIEW]`.

---

## 1. Visual Identity & Aesthetic Principles (`D72`, `D114`, `D115`)

- **Approved Direction:** **Anime-Inspired Stylized Fantasy 3D** (`D114`) set in an original pre-industrial fantasy world where rule-bound magic coexists with everyday community life, craftsmanship, and wilderness adventure (`D61`, `D62`, `D72`).
- **Principle-Only Reference Synthesis (Zero Asset or IP Imitation):**
  - **Lived-In World & Community Warmth (Reference Principle: *Palia*):** Welcoming architectural proportions, readable wood/stone/plaster material grouping, cozy habitable spaces, harmonious value/saturation control, and an inviting sense of belonging in settlements.
  - **Character Appeal, Arcane Clarity & Wonder (Reference Principle: *Genshin Impact*):** Clean anime-inspired facial/silhouette readability at third-person camera distances (`D75`), warm subsurface skin ramp transitions, legible magical and combat visual effects against natural backdrops, and evocative frontier vistas.
- **Originality & Anti-Plagiarism Mandate (`D115`, `D121`):**
  - **Strictly Forbidden:** Copying character designs, recognizable costumes, signature architectural silhouettes, emblems, UI layouts, shaders, audio, or copyrighted assets from *Palia*, *Genshin Impact*, or any external IP.
  - **Generative Prompt Ban:** External franchise titles and copyrighted screenshots/artwork must **NEVER** appear in text or image inputs passed to 3D or texture generation workflows.

---

## 2. Hardware Ceiling & Unity 6 URP Rendering Baseline (`D116`)

1. **Target Hardware Ceiling (`LOCKED` / `VERIFIED`):**
   - **GPU Baseline:** NVIDIA GeForce RTX 3050 Laptop (`4096 MiB` Dedicated VRAM, paired with 14-core CPU and `32 GiB` system RAM).
   - **Runtime Target:** `1920 x 1080` resolution at `>= 60 FPS` (`<= 16.67 ms` frame budget), holding total Dedicated VRAM below **`3.5 GiB`** on Standalone Builds.
2. **Rendering Pipeline & Stylized Shader Architecture:**
   - **Engine & Pipeline (`LOCKED` / `VERIFIED`):** Unity `6000.0.74f1`, Universal Render Pipeline (`URP 17.0.4`), Linear Color Space, Forward+, native Unity 6 **RenderGraph** (`Compatibility Mode = OFF`).
   - **SRP Batcher Discipline:** All production stylized shaders (`CharacterToon`, `WorldStylized`, `FoliageWind`, `ArcaneVFX`) must maintain identical `UnityPerMaterial` constant-buffer layouts across passes (`SRP Batcher` compatible) and strip cleanly on headless Dedicated Server builds.
3. **Texture, Material & Modular Reuse Discipline (`D118`):**
   - **Resolution Caps:** Maximum working texture resolution is **`2048 x 2048`** (Power-of-Two); prioritize **`512 x 512`** or **`1024 x 1024`** for modular trims, props, foliage, and VFX masks.
   - **Color vs. Data Separation:** Tag `BaseColor` and `Emission` as **sRGB**; tag `Normal` (**OpenGL `+Y`** convention), `Roughness/Smoothness`, `Metallic`, `AmbientOcclusion`, `Flowmap`, and `PackedMask` (`R=Metallic, G=AO, B=Detail/Mask, A=Smoothness`) as **Linear**.
   - **Modular Reuse (`D118`):** Prioritize trim sheets, shared stylized master shaders, modular architectural kits, and retargetable animations so visual richness scales without linear VRAM growth.

---

## 3. Character Construction, Modular NPC Diversity & Licensing (`D104`, `D117`–`D121`)

1. **Multi-Part Humanoid Standard:**
   - Stylized humanoid characters use clean **Multi-Part unwelded construction** (`Hair` / `Head + Ears + Separate 3D Eyeballs + Lip-Welded Interior Mouth Bag` / `Body + Open Collar`, sharing zero welded hair-to-skin or collar-to-neck boundary triangles) governed by **one unified root `LODGroup`**.
   - Facial 3D BlendShapes (`Blink`, `Mouth_Smile`, `Mouth_Open`, `Mouth_Talk`) deform real 3D eyelids and lip-welded oral geometry with custom split normals preserved on import (`normalImportMode = Import`).
2. **Modular NPC Diversity Blueprint (Zero Clone Syndrome Within `4096 MiB` VRAM):**
   - Settlement and frontier populations achieve distinct silhouettes across **`4–5` reusable body archetypes** without exploding unique rig, shader, or texture memory:
     1. **Youth / Agile Resident Archetype:** `VRoid` (`CC0` / first-party authored anime head, hair, and relaxed 5-finger hands).
     2. **Muscular Craftsperson / Heavy Laborer Archetype:** `MPFB2` (`CC0` muscular somatic base retopologized and proportioned to match the stylized anime head-to-body ratio, e.g., `[Illustrative Example]` mason or smith build).
     3. **Elder / Scholarly Mentor Archetype:** `MPFB2` (`CC0` aged posture and silhouette stylized for community warmth).
     4. **Stout / Welcoming Townsfolk Archetype:** `MPFB2` (`CC0` broad, approachable town resident silhouette, e.g., `[Illustrative Example]` innkeeper or merchant build).
     5. **Modular Outer Garments, Hair & Palette Variations:** Open-weight `MIT` 3D generation (`microsoft/TRELLIS.2-4B`, used strictly for **outer garments, tunics, aprons, cloaks, and props only**—never raw heads or hands) delighted, retopologized, and UV-standardized in Blender `4.5 LTS`, combined with interchangeable hair/headgear modules and ramp-palette variations rendered through the **unified `CharacterToon` URP shader**.
3. **AI Quarantine & Worldwide Commercial License Purity (`D104`, `D120`, `D121`):**
   - Raw AI-generated meshes are **strictly prohibited** in runtime `Assets/`. Every AI-assisted garment or prop must pass Base Color delighting, Blender `4.5 LTS` retopology/UV cleanup, material standardization, and Unity URP Visual QA.
   - Models carrying territorial commercial restrictions (including `Hunyuan3D-2.1` EU/UK/South Korea exclusions) or unapproved attribution encumbrances are banned. Every asset records `sourceProvider`, `license`, `commercialUseVerified`, and SHA-256 hashes per [`Contracts/asset_contract.json`](asset_contract.json).

---

## 4. Vertical Slice Look-Development & `[STOP-ART-REVIEW]` Protocol (`D114`)

1. **Holistic Profession-Neutral World Showcase:**
   - The Vertical Slice Look-Development scene (`VerticalSlice_LookDev.unity`) pairs a warm, lived-in **Settlement Hub** (modular timber/plaster/stone architecture, contract board, neutral artisan workbench, warm arcane lantern lighting) with an adjacent **Frontier Clearing** (stylized terrain, wind-animated foliage, harvestable resource node, arcane sentinel, and 3rd-person action readability).
2. **Mandatory Closed-Loop Unity URP Visual Evidence:**
   - All final visual sign-off artifacts—6-view Contact Sheets, Wireframes, UV Checkers, close-up & 3rd-person hero portraits, `4`-BlendShape expression strips, and `>= 8`-frame chronological Combat/Gathering/Crafting VFX Filmstrips (`Anticipation`, `ActiveOrImpact`, `Recovery`)—are verified inside **Unity `6000.0.74f1` URP Linear** lighting and reviewed at **`[STOP-ART-REVIEW]`** to lock `Art Bible v1.0` and enforce **`Art Freeze`**.

---

## 5. Verification Ledger Toward `Art Bible v1.0`

| Parameter Group | Current Status | `v1.0` Lock Condition |
|---|---|---|
| Blender `4.5.4 LTS` -> Unity `6000.0.74f1` URP `17.0.4` RenderGraph & SRP Batcher Pipeline | `VERIFIED` | Verified in Phase 2A Standalone baseline (`144.0 FPS`, `0.146 GiB` VRAM) and Phase 4 Look-Dev (`4/4` shaders `SRP Batcher == 0`). |
| Vertical Slice Hero (`Rev 6.1.0`), 16-Asset Kit, Stylized Toon Shaders & Trajectory VFX | `GATE_1_PASS` / `GATE_2_PENDING` | Blind Independent Gate 2 Audit + Owner `[STOP-ART-REVIEW]` -> locks `Art Bible v1.0` & **`Art Freeze`**. |
| Character, Modular NPC, Prop, Architecture & VFX Final `v1.0` Polycount / Palette / LOD Locks | `UNVERIFIED` | Locked upon Owner `[STOP-ART-REVIEW]` approval of the Phase 4 Vertical Slice Look-Dev showcase. |
| Full Vertical Slice Standalone RTX 3050 `1920x1080` URP Shadow/SSAO/VRAM Budget (`< 3.5 GiB`) | `UNVERIFIED` | Final Standalone Client + Online Vertical Slice profiling in `P4-05` / `P4-QA` (`D116`). |
