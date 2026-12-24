# GIF background and spritesheet animation boundaries

This ADR records the repository owner's confirmed boundaries, decided on 2026-12-23, for adding animated GIF backgrounds to Custom Backgrounds while retaining and completing fixed-grid spritesheet animation. Video formats, background series, music, custom startup logos, and GIF support for map marks remain outside this work.

## Selecting and composing animated backgrounds

- `"spriteType": "Animated"` means that a background advances through frames, not that it must use a particular image container. The source is classified from its actual content rather than its filename extension.
- A GIF87a or GIF89a source uses the GIF decoder and takes its dimensions from the GIF canvas. `animationImportInfo` is not required for that source; supplying fixed-grid import information alongside GIF content is a configuration error.
- Non-GIF raster sources keep the existing fixed-grid loader and require `animationImportInfo`. A `.gif` file or damaged GIF prefix that cannot be decoded receives a GIF or image diagnostic, not a misleading missing-spritesheet-metadata error.
- Valid GIF playback presents fully composed canvas frames. Frame composition must account for the format's palettes, transparency, interlacing, frame offsets, compositing, and disposal behavior rather than displaying raw sub-frames independently.

## Intrinsic time and repetition

- GIF backgrounds use the delay encoded for each frame. There is no new GIF speed, multiplier, or fixed-rate replacement setting. Fixed-grid backgrounds continue to use their single `SecondsPerFrame` value.
- A missing Graphic Control Extension delay, an explicit zero delay, and a delay of one centisecond are normalized to 100 ms. Delays of at least two centiseconds retain their encoded value. This is a deliberate viewer-compatibility policy, not a claim that every GIF decoder must use it. Single-frame GIFs and fixed-grid backgrounds are unaffected.
- A loop count of zero repeats indefinitely. A finite nonzero count means the initial complete pass followed by that many additional passes under this project's explicit policy; an absent loop extension means one pass only.
- When a finite GIF finishes, it remains on its final fully composed frame until the background is deactivated. Each later activation starts that GIF at frame zero with a fresh pass budget. Infinite GIF backgrounds and existing fixed-grid spritesheets instead retain their frame index and timing state while inactive. They do not replay missed time, although an already overdue timer may advance one frame when the object becomes active again.

## Shared playback correction and failure ownership

- Backgrounds and animated map marks share animation playback code. The corrected final-frame behavior and any common timing correction belong there so both users receive the spritesheet fix. GIF loading, GIF timing and loop policy, and new failure behavior remain specific to backgrounds; map marks do not acquire a GIF configuration type.
- Invalid animated backgrounds fail fast at the existing construction or registration boundary with a concrete diagnostic that identifies the affected configuration or file and the reason. Invalid examples include missing required settings, an unsupported or corrupt image, an invalid fixed-grid division, and an unusable GIF. No half-registered background, best-effort first frame, or synthetic placeholder is presented as a substitute.
- The diagnostic is written for the mod author, including an affected registration that stops the registering mod's initialization path. This work does not add a player-facing error interface. When a custom background cannot be used, the game retains its vanilla or previously valid presentation. This does not authorize fabricating successful results from ignored image-decoder failures.

## Decoder code and prerequisite delivery

- No supported native animated-GIF decoding path was found in the original game, and the reviewed existing NuGet programs did not provide a compatible pure-managed `net35` decoder with suitable licensing and packaging. The chosen delivery model is therefore a separate pure-managed `net35` decoder class library in this repository.
- The decoder builds to its own prerequisite assembly. The mod references the sibling library project and explicitly packages that assembly and its required license notices under the mod's `data` directory. No local NuGet feed or public package publication is introduced by this decision. A clean package build must include the prerequisite; its presence in the archive alone does not prove that the game can load it from that location, so actual runtime loading from the packaged layout is an acceptance requirement.
- The decoder starts from an adaptation of [WestHillApps/UniGif](https://github.com/westhillapps/UniGif) at commit `95a7610cd667fa9f36de204f8dc46c07f4de2e6c`, which is distributed under the MIT License with copyright held by WestHillApps (Hironari Nishioka). The copyright and permission notice must be retained in source and binary distributions.
- The upstream decoder is a starting point, not an accepted dependency unchanged. Its Unity texture and coroutine coupling must be replaced by the standalone library contract, and unsupported or permissive upstream behavior must be audited and brought under this ADR's composition, timing, repeat, failure, and resource rules. The adapted code is a derivative and remains this project's maintenance and verification responsibility.

## Resource governance

- GIF frames are fully decoded and composed during registration. Streaming or on-demand playback is not selected. The decoder contract enforces explicit budgets supplied as parameters; it must not bake in guessed production limits or rely on unbounded allocation.
- The final numeric limits are a recorded implementation prerequisite, not a silently assumed part of this ADR. Before GIF playback is accepted or enabled for release, the implementation must exercise representative and worst-case fixtures through a measurement harness and report retained and peak memory, texture and sprite copies, registration latency, and safety margin for a defined runtime and hardware baseline. It then proposes fixed, documented canvas, frame-count, encoded-input, and decoded-memory limits together with the author workloads they support.
- The repository owner explicitly approves those fixed limits. If measurements cannot establish a safe envelope on the supported baseline, the evidence returns with a smaller proposal instead of a default chosen by the implementer. Exceeding an approved limit produces the same contextual rejection and names the exceeded budget.
- Development and measurement builds may exercise the complete GIF playback path under controlled ceilings. Until approval is recorded, GIF playback is not accepted or enabled for release. This is an acceptance and release gate, not a runtime feature flag or a second playback path.
