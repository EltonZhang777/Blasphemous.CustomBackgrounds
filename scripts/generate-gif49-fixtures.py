#!/usr/bin/env python3
"""Rebuild the small binary fixtures for issue #49.

SPDX-License-Identifier: CC0-1.0

Except for the 43-byte Pillow capture below, this file is project-authored and uses
only the Python standard library. It is development provenance, not a runtime or
test dependency. All fixture hex/palettes/indices are intentionally reviewable.
Run from any directory: python scripts/generate-gif49-fixtures.py
"""

from hashlib import sha256
from pathlib import Path
import struct


OUT = Path(__file__).resolve().parents[1] / "Blasphemous.CustomBackgrounds.Tests" / "Gif" / "Fixtures"
R, G, B, W = (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 255)
Y, C, M, K = (255, 255, 0), (0, 255, 255), (255, 0, 255), (0, 0, 0)
RGBW = (R, G, B, W)
YCMK = (Y, C, M, K)


def u16(value):
    assert 0 <= value <= 0xFFFF
    return struct.pack("<H", value)


def table_bits(palette):
    count = len(palette)
    assert count in (2, 4, 8, 16, 32, 64, 128, 256)
    return count.bit_length() - 1


def table_bytes(palette):
    return bytes(channel for colour in palette for channel in colour)


class BitWriter:
    def __init__(self):
        self.data = bytearray()
        self.accumulator = 0
        self.bits = 0

    def write(self, code, width):
        assert 0 <= code < (1 << width)
        self.accumulator |= code << self.bits
        self.bits += width
        while self.bits >= 8:
            self.data.append(self.accumulator & 0xFF)
            self.accumulator >>= 8
            self.bits -= 8

    def finish(self):
        if self.bits:
            self.data.append(self.accumulator & 0xFF)
        return bytes(self.data)


def lzw_encode(indices, minimum_code_size=2):
    """Straightforward GIF LZW, with string-table backreferences and width growth."""
    assert len(indices) > 0
    clear = 1 << minimum_code_size
    end = clear + 1
    width = minimum_code_size + 1
    next_code = end + 1
    table = {}
    writer = BitWriter()
    writer.write(clear, width)
    prefix = indices[0]
    assert prefix < clear
    for suffix in indices[1:]:
        assert suffix < clear
        key = (prefix, suffix)
        if key in table:
            prefix = table[key]
            continue
        writer.write(prefix, width)
        if next_code < 4096:
            table[key] = next_code
            next_code += 1
            # The encoder dictionary is one entry ahead: the decoder learns an
            # entry only when it receives the following code. Widen after that
            # following code has been emitted, not before it.
            if next_code > (1 << width) and width < 12:
                width += 1
        prefix = suffix
    writer.write(prefix, width)
    writer.write(end, width)
    return writer.finish()


def gce(delay=None, transparent=None, disposal=0):
    assert 0 <= disposal <= 7
    packed = (disposal << 2) | (1 if transparent is not None else 0)
    delay_value = 0 if delay is None else delay
    transparent_value = 0 if transparent is None else transparent
    assert 0 <= transparent_value <= 255
    return b"\x21\xF9\x04" + bytes([packed]) + u16(delay_value) + bytes([transparent_value, 0])


def loop_extension(count, application="NETSCAPE2.0"):
    name = application.encode("ascii")
    assert len(name) == 11
    return b"\x21\xFF\x0B" + name + b"\x03\x01" + u16(count) + b"\x00"


def comment(text):
    payload = text.encode("ascii")
    assert 0 < len(payload) <= 255
    return b"\x21\xFE" + bytes([len(payload)]) + payload + b"\x00"


def unknown_application():
    # An eleven-byte application identifier/auth block followed by ignorable data.
    return b"\x21\xFF\x0BX49DEMO\x00\x00\x00\x00\x03\x01\x02\x03\x00"


def subblocks(data):
    assert len(data) > 0
    result = bytearray()
    for start in range(0, len(data), 255):
        block = data[start:start + 255]
        result.append(len(block))
        result.extend(block)
    result.append(0)
    return bytes(result)


def image(indices, width, height, left=0, top=0, *, local=None, interlaced=False, minimum_code_size=2):
    assert len(indices) == width * height
    packed = (0x80 | (table_bits(local) - 1) if local is not None else 0) | (0x40 if interlaced else 0)
    result = bytearray(b"\x2C" + u16(left) + u16(top) + u16(width) + u16(height) + bytes([packed]))
    if local is not None:
        result.extend(table_bytes(local))
    result.append(minimum_code_size)
    result.extend(subblocks(lzw_encode(indices, minimum_code_size)))
    return bytes(result)


def gif(width, height, palette, parts, *, version=b"89a"):
    header = b"GIF" + version
    packed = 0x80 | 0x70 | (table_bits(palette) - 1) if palette is not None else 0x00
    screen = struct.pack("<HH", width, height) + bytes([packed, 0, 0])
    global_table = table_bytes(palette) if palette is not None else b""
    return header + screen + global_table + b"".join(parts) + b"\x3B"


def fixtures():
    files = {}

    # Real Pillow output, independently reproducible with Pillow 12.3.0:
    # Image.new("RGB", (1, 1), (0xB9, 0x17, 0x16)).save(buffer, format="GIF")
    # This is the same 43-byte palette-mode GIF87a used by the earlier tracer tests.
    files["01_pillow_single_gif87a_1x1.gif"] = bytes.fromhex(
        "47494638376101000100810000B917160000000000000000002C000000000100010000080400010404003B")

    # Single 89a image on a larger logical canvas, offset into the right/bottom
    # corner. Transparent raw index 1 leaves the initially transparent first
    # subrectangle pixel untouched; index 2 paints blue at bottom-right.
    files["02_single_89a_gct_subrect_transparent.gif"] = gif(3, 2, RGBW, [
        gce(delay=0, transparent=1, disposal=2),
        image([1, 2], 2, 1, left=1, top=1),
    ])

    # Seven full-canvas authored deltas, all opaque or transparent-red over the
    # displayed canvas. Raw delays: absent, 0, 1, 2, 7, 100, and 65535 cs.
    files["03_multi_89a_raw_delays_delta_loop0.gif"] = gif(2, 1, RGBW, [
        image([0, 1], 2, 1),
        gce(delay=0), image([1, 2], 2, 1),
        gce(delay=1, transparent=0), image([2, 0], 2, 1),
        gce(delay=2, transparent=1), image([3, 1], 2, 1),
        gce(delay=7, transparent=1, disposal=1), image([1, 1], 2, 1),
        gce(delay=100), image([0, 2], 2, 1),
        gce(delay=65535), image([1, 3], 2, 1),
        loop_extension(0),
    ])

    # Disposal 0 retains, 1 retains, 2 clears its painted right column, and 3
    # restores the pre-draw baseline even when followed by another frame.
    # Finite raw repetition of two passes; timing/completion belongs to #50.
    files["04_multi_89a_disposal0123_loopfinite.gif"] = gif(2, 2, RGBW, [
        gce(delay=2, disposal=0), image([0, 1, 1, 2], 2, 2),
        gce(delay=3, disposal=1), image([3, 3], 2, 1, left=0, top=0),
        gce(delay=4, disposal=2), image([2, 3], 1, 2, left=1, top=0),
        gce(delay=5, disposal=3), image([0, 2], 2, 1, left=0, top=1),
        gce(delay=6, disposal=0), image([0, 3], 2, 1, left=0, top=1),
        loop_extension(2),
    ])

    # GIF87a multiple images, no timing extensions. The first fills the canvas
    # using the GCT. The second is a local-colour, interlaced right/bottom-edge
    # subrectangle. Its stored rows are pass order 0 then 2 then 1 for height 3.
    # The third paints a top/left corner pixel with another LCT.
    files["05_multi_87a_lct_interlaced_edges.gif"] = gif(3, 4, RGBW, [
        image([0, 1, 2, 3, 3, 0, 1, 2, 3, 2, 0, 1], 3, 4),
        image([0, 1, 2, 3, 1, 2], 2, 3, left=1, top=1, local=YCMK, interlaced=True),
        image([3], 1, 1, left=0, top=0, local=YCMK),
    ], version=b"87a")

    # 89a without a GCT, using different LCTs on each frame. Exercises initial
    # transparency from a first-frame subrectangle, benign comment and unknown
    # application extension blocks, and ANIMEXTS1.0 as the finite loop spelling.
    files["06_multi_89a_lcts_benign_extensions_loop1.gif"] = gif(2, 1, None, [
        comment("GIF #49 project-authored fixture: comment and app blocks are benign"),
        loop_extension(1, "ANIMEXTS1.0"),
        image([0], 1, 1, left=1, top=0, local=YCMK),
        unknown_application(),
        gce(delay=2),
        image([3, 2], 2, 1, local=RGBW),
        comment("trailing benign comment"),
    ])
    return files


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    files = fixtures()
    lines = []
    for name in sorted(files):
        data = files[name]
        (OUT / name).write_bytes(data)
        digest = sha256(data).hexdigest()
        lines.append(f"{digest}  {name}")
        print(f"{name}: {len(data)} bytes {digest}")
    (OUT / "SHA256SUMS.txt").write_bytes(("\n".join(lines) + "\n").encode("ascii"))


if __name__ == "__main__":
    main()
