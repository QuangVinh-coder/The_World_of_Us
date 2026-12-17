# ART BIBLE (`v1.0` — `OWNER_LOCKED` / `ART FREEZE`) — Anime-Inspired Stylized Fantasy 3D

> **Document Status:** **`OWNER_LOCKED` (`v1.0`, `2026-12-17`)** · **`VERIFIED` (`P4-01` Blind Independent Gate 2 `PASS` + Owner `[STOP-ART-REVIEW]` Sign-Off)**
> **Art Freeze Mandate (`D114`, `D134`):** All Phase 4 Vertical Slice character, settlement, frontier, shader, and VFX assets are **FROZEN** at `v1.0` during `P4-02`–`P4-05` online gameplay, UI/audio polish, and playtest execution. No further visual iterations on frozen `P4-01` art are permitted unless a blocking runtime defect occurs; new Modular NPCs and biome expansions unlock strictly in Phase 5 after real-player playtest evidence (`D105`, `D127`).

---

## 1. Visual Identity & Aesthetic Principles (`D72`, `D114`, `D115`)

- **Locked Direction:** **Anime-Inspired Stylized Fantasy 3D** (`D114`) set in an original pre-industrial fantasy world where rule-bound magic coexists with community life, craftsmanship, and wilderness adventure (`D61`, `D62`, `D72`).
- **Principle-Only Reference Synthesis (Zero Asset or IP Imitation):**
  - **Lived-In World & Community Warmth (*Palia* Principle):** Welcoming timber/plaster/stone architectural proportions, cozy Settlement Hub sightlines, harmonious value/saturation control, and warm amber lantern contrast.
  - **Character Appeal, Arcane Clarity & Wonder (*Genshin Impact* Principle):** Crisp anime facial/silhouette readability at `3.8 m` 3rd-person camera framing (`D75`), warm peach subsurface skin ramp `(248, 207, 186)` with cel-shaded terminators, clear hair silk anisotropy, and legible cyan/gold arcane VFX against natural Frontier foliage.
- **Originality & Anti-Plagiarism Lock (`D115`, `D121`):** Zero copied IP silhouettes, costumes, emblems, shaders, or franchise prompts; 100% worldwide commercial-clean licenses verified per asset.

---

## 2. Locked Hardware Ceiling & Unity 6 URP `17.0.4` Shader Spec (`D116`)

1. **Target Hardware Ceiling (`LOCKED` / `VERIFIED`):**
   - **GPU Baseline:** NVIDIA GeForce RTX 3050 Laptop (**`4096 MiB` Dedicated VRAM**, `32 GiB` RAM, 14-core CPU).
   - **Runtime Target:** `1920 x 1080`, `>= 60 FPS` (`<= 16.67 ms` frame budget), Standalone Dedicated VRAM **`< 3.5 GiB`**.
   - **Verified `P4-01` Look-Dev Baseline (`VerticalSlice_LookDev.unity`):** **`151.89–155.54 FPS`** (`6.43–6.58 ms`), **`416–479 MiB`** clean device VRAM (`Forward+`, native RenderGraph, Linear Color Space, HDR, Neutral Tonemapping, Bloom threshold `> 1.0`), `0` resource leaks across `32` pool cycles. *(Final full-online Standalone build soak remains gated at `P4-05` / `P4-QA` per `D116`.)*
2. **Locked URP `17.0.4` Stylized Shader Set (`4/4` `SRP Batcher == 0`, `#if UNITY_SERVER` Stripped):**
   - `VerticalSlice/CharacterToon`: 5-band discrete `PackedMask.b` cel shader (`64` leather, `110` cloth, `170` anisotropic silk hair, `212` un-tinted ivory-white oral/teeth cel `0.93 + 0.09 * sunlight`, `255` warm peach subsurface skin) plus `_Overlay` pass for crisp brows, lashes, irises, and eye highlights.
   - `VerticalSlice/WorldStylized`: Squared AO crevice darkening, ground-bounce height gradient, roughness-modulated specular facet, and masked `_EmissionMap` arcane inlays.
   - `VerticalSlice/FoliageWind`: Two-sided (`Cull Off`) stem-anchored world-phase wind + tip flutter, mip alpha-edge color recovery, and warm backlit leaf transmission.
   - `VerticalSlice/ArcaneVFX`: Additive soft-tapered ribbon/ring/spark shader (`ZWrite Off`, `Blend SrcAlpha One`) keeping overdraw bounded (`meanLayers <= 5.6`).
3. **Locked Texture & Channel Packing Policy (`D118`):**
   - Maximum working texture resolution: **`2048 x 2048`** Power-of-Two (`1024 x 1024` / `512 x 512` for secondary Frontier/prop/VFX atlases; `10/10` `P4-01` runtime textures verified POT `<= 2048`).
   - **sRGB:** `_BaseColor`, `_Emission`. **Linear:** `_Normal` (**OpenGL `+Y`**), `_PackedMask` (`R=Metallic, G=AO, B=DiscreteRampId [NEAREST], A=Smoothness`).

---

## 3. Locked Hero Budget, Multi-Part Standard & Modular NPC Diversity Blueprint (`D104`, `D117`–`D121`)

1. **Locked Hero Character Budget (`Character_VerticalSliceResident` `Rev 6.1.2`):**
   - **Height & Transform:** `1.732 m` standing height, `+Y Up`, `+Z Forward`, applied scale `1.0`, bottom-center feet pivot.
   - **Unwelded 6-Part Multi-Part Geometry Under One Root `LODGroup`:**
     - `LOD0` (`Detail`, screen height `>= 0.25`, `~0..9 m`): **`<= 25,000` tris** (`24,738` locked: Head `8,268`, Hair `6,622`, Neck `1,194`, Hands `2,392`, Body `6,062`, Collar `200`).
     - `LOD1` (`Distance`, screen height `0.01..0.25`, `> 9 m` crowd optimization): **`<= 12,000` tris** (`11,529` locked: Head `3,500`, Hair `1,986`, Neck `449`, Hands `1,210`, Body `4,184`, Collar `200`).
     - Clean tailored `6.46 cm` front neckline (`0` BVH collar-to-neck intersections across `627` animation frames), preserved custom split normals (`normalImportMode = Import`, `blendShapeNormalImportMode = Import`).
   - **Rig, Expressions & Sockets:** `40` bones (`12` secondary hair spring bones @ `~0.005 ms`, `8` finger grip curl bones at `0.0°` bind rest), `<= 4` weights/vertex, `6` sockets (`Socket_Feet`, `Socket_ImpactCenter`, `Socket_Chest`, `Socket_RightHand`, `Socket_WeaponBase`, `Socket_WeaponTip`), `9` clips, `3` `60 Hz` swing trajectories (`min_tip_y >= 0.05 m`, `<= 10 mm` ribbon error), and `4` native 3D facial BlendShapes (`Blink` Option 2 with `+0.45 mm` front lash rim clearance, `Mouth_Smile` Candidate B compact closed-eye toothy grin, `Mouth_Open`, `Mouth_Talk`; `0.0 mm` sealed lips on `Neutral`/`Blink`).
2. **Modular NPC Diversity Blueprint (Phase 5 Expansion Standard — Zero Clone Syndrome Within `4096 MiB` VRAM):**
   - Settlement and frontier populations scale cleanly across **`4–5` reusable body archetypes** sharing the unified `CharacterToon` shader and retargeting rules:
     1. **Youth / Agile Resident Archetype:** `VRoid` (`CC0` / first-party authored anime head, hair, and relaxed 5-finger hands).
     2. **Muscular Craftsperson / Heavy Laborer Archetype:** `MPFB2` (`CC0` muscular somatic base retopologized and proportioned to match the anime head-to-body ratio, e.g., `[Illustrative Example]` mason or smith build).
     3. **Elder / Scholarly Mentor Archetype:** `MPFB2` (`CC0` aged posture/silhouette stylized for community warmth).
     4. **Stout / Welcoming Townsfolk Archetype:** `MPFB2` (`CC0` broad, approachable town resident silhouette, e.g., `[Illustrative Example]` innkeeper or merchant build).
     5. **Modular Outer Garments, Hair & Palette Variations:** Open-weight `MIT` 3D generation (`microsoft/TRELLIS.2-4B`, strictly for **outer garments, tunics, aprons, cloaks, and props only**—never raw heads or hands) delighted, retopologized, and UV-standardized in Blender `4.5 LTS`, paired with interchangeable hair/headgear modules and ramp-palette variations.
3. **AI Quarantine & Worldwide Commercial License Lock (`D104`, `D120`, `D121`):**
   - Raw AI meshes are permanently banned from runtime `Assets/`. Models with territorial commercial exclusions (such as `Hunyuan3D-2.1`) or unverified attribution encumbrances are banned. Every asset carries a verified 14-field `.manifest.json` (`sourceProvider`, `license`, `commercialUseVerified`, `delightingVerified`, live SHA-256) per [`Contracts/asset_contract.json`](asset_contract.json).

---

## 4. `v1.0` Verification & Freeze Ledger

| Parameter Group | Status | Locked Empirical Evidence |
|---|---|---|
| Hero `Rev 6.1.2` + `15` Settlement/Frontier Assets (`16/16` Kit) | **`LOCKED` / `VERIFIED`** | Blind Gate 2 `PASS` (`0` FAIL): `24,738`/`11,529` tris, `10/10` POT `<= 2048` textures, `16/16` commercial-clean manifests, `3/3` `60 Hz` trajectories. |
| URP `17.0.4` Stylized Toon/World/Foliage/VFX Shaders & Look-Dev | **`LOCKED` / `VERIFIED`** | Blind Gate 2 `PASS`: `4/4` `SRP Batcher == 0`, `UNITY_SERVER` stripped (`0` GPU deps), `151.89–155.54 FPS`, `0` pool leaks, `5` 12-frame VFX filmstrips. |
| Owner `[STOP-ART-REVIEW]` Aesthetic Approval & **`Art Freeze`** | **`OWNER_LOCKED` (`2026-12-17`)** | Approved by Owner on `Rev 6.1.2` Unity URP showcase; `LODGroup` (`0.25`/`0.01`) locked; frozen for `P4-02`–`P4-05`. |
| Full-Online Windows Standalone Client `< 3.5 GiB` VRAM Soak (`D116`) | `LOCKED` / `UNVERIFIED` | Scheduled for final Standalone executable + multi-bot soak in `P4-05` / `P4-QA`. |
