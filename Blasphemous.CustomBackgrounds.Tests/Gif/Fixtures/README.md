# GIF #49 binary fixtures

These six small GIF files are committed test inputs, not product assets. They are
loaded from disk only by `GifBinaryFixtureTests`; the production/decoder boundary
receives a `byte[]` and has no Pillow, Python, file-system or tool dependency.
`SHA256SUMS.txt` records the SHA-256 digest of every GIF in this folder.
The test suite verifies the digests and rejects unlisted/missing `.gif` files.

## Provenance and regeneration

Run `python scripts/generate-gif49-fixtures.py` from any directory to regenerate the
binaries and checksum manifest deterministically using only the Python standard library.
The generator is original project code under `SPDX-License-Identifier: CC0-1.0`. Fixture
02 through 06 are project-authored output of that script and are offered under the same
CC0 dedication. They contain no third-party artwork or code.

Fixture 01 is an actual 43-byte `GIF87a` captured from the development-only Pillow
12.3.0 encoder with:

```python
from PIL import Image
from io import BytesIO
buffer = BytesIO()
Image.new("RGB", (1, 1), (0xB9, 0x17, 0x16)).save(buffer, format="GIF")
assert buffer.getvalue().hex().upper() == (
    "47494638376101000100810000B917160000000000000000"
    "002C000000000100010000080400010404003B")
```

The generator embeds those captured bytes and does not invoke Pillow. Pillow is not
installed or redistributed by this repository, is not a runtime/test dependency, and
was used only as an independent development cross-check; its own license is HPND.
Its decoded RGB is `B9 17 16 FF` in top-down RGBA.

## Coverage and independently checked pixels

All pixel expectations in `GifBinaryFixtureTests` are literal/manual RGBA assertions
from the authored palettes, indices, offsets, interlace passes and disposal history.
Legend: opaque palette colours R red, G green, B blue, W white, Y yellow, C cyan,
M magenta, K black; `.` is transparent black `00 00 00 00`.

| File | Version / canvas | Authored coverage | Frames in display order |
| --- | --- | --- | --- |
| `01_pillow_single_gif87a_1x1.gif` | 87a, 1x1 | Pillow-generated single image, GCT 2 entries, absent delay/loop | `B9 17 16` |
| `02_single_89a_gct_subrect_transparent.gif` | 89a, 3x2 | GCT, one image, GCE delay present 0, transparency index 1, disposal 2, 2x1 subrect at right/bottom edge `(1,1)` | `... / ..B` |
| `03_multi_89a_raw_delays_delta_loop0.gif` | 89a, 2x1 | GCT, seven full-canvas authored delta images with opaque/transparent raw indices, raw delays absent/0/1/2/7/100/65535 cs, NETSCAPE loop 0 | `RG, GB, BB, WB, WB, RB, GW` |
| `04_multi_89a_disposal0123_loopfinite.gif` | 89a, 2x2 | GCT, five images using disposal 0 then 1, 2, 3, 3; subrectangles, transparent cleared canvas, consecutive restore, raw delays 2/3/4/5/6 cs, NETSCAPE loop 2 | `RG/GB`, `WW/GB`, `WB/GW`, `W./RB`, `W./RW` |
| `05_multi_87a_lct_interlaced_edges.gif` | 87a, 3x4 | GCT first image; two later images with local YCMK table overriding GCT; interlaced height-3 right/bottom subrect at `(1,1)`; top/left corner 1x1; absent delay/loop | `RGB/WWR/GBW/BRG`, `RGB/WYC/GCM/BMK`, `KGB/WYC/GCM/BMK` |
| `06_multi_89a_lcts_benign_extensions_loop1.gif` | 89a, 2x1 | no GCT; different LCT per frame; first image only right pixel; benign comment before/trailing and unknown application block between; ANIMEXTS1.0 raw loop 1; first delay absent, second raw delay 2 cs | `.Y`, `WB` |

`W` in fixture 01 above is not a pixel symbol; its four channel bytes are
`0xB9, 0x17, 0x16, 0xFF`.

## Pixel convention and independent-tool differences

The decoder's documented convention, inherited from the pure GIF tracer, is a
top-down row-major RGBA canvas initialized to transparent black `(0,0,0,0)`.
Opaque palette pixels are `(R,G,B,255)`. A raw index marked transparent by the GCE
does not paint and does not palette-lookup; it leaves the prior displayed canvas
pixel. Disposal 2 clears its authored image rectangle to transparent black.
Disposal 3 restores the canvas baseline captured before that image was painted,
including for consecutive disposal-3 frames. The logical-screen background index
and palette are not substituted for these transparent pixels. Raw delay seconds
and repetition metadata are not normalized by this decoder.

Pillow 12.3.0 was used during development to open all six fixtures, report their
format/canvas/frame count and decode each displayed frame to RGBA. Opaque pixels,
geometry, interlace, per-frame LCTs and frame count agree with the table above.
Two tool-convention differences were observed and are intentionally not copied:

* Pillow retains some palette RGB bytes under alpha 0; the pure decoder normalizes
  all transparent pixels to `(0,0,0,0)`.
* Pillow fills disposal-2 rectangles (and fixture 06's unpainted first canvas when
  no GCE is present) with the GCT background index 0 (red/yellow) rather than
  transparent black. That is why Pillow's RGBA for frames 04/3, 04/4 and 06/0 differs
  from the project convention above. Those frames are still valid GIF inputs; the
  expected alpha-zero RGB and restored pixels follow this project's documented
  transparent-canvas contract and existing #48 behavior.

Pillow reports durations in milliseconds after normalizing absent and present
centiseconds; the pure decoder assertions use the raw authored centisecond fields.
Loop-count and raw-delay preservation are checked from the GIF bytes through the
decoder API, not inferred from Pillow's `info` dictionary.
