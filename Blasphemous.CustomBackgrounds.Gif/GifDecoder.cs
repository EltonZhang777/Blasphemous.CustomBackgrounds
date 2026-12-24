/*
 * Adapted from WestHillApps/UniGif at revision
 * 95a7610cd667fa9f36de204f8dc46c07f4de2e6c (Assets/UniGif/UniGifDecoder.cs).
 *
 * UniGif
 * Copyright (c) 2015 WestHillApps (Hironari Nishioka)
 * This software is released under the MIT License.
 * http://opensource.org/licenses/mit-license.php
 *
 * MIT License
 *
 * Copyright (c) 2015 WestHillApps (Hironari Nishioka)
 *
 * Permission is hereby granted, free of charge, to any person obtaining a copy
 * of this software and associated documentation files (the "Software"), to deal
 * in the Software without restriction, including without limitation the rights
 * to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
 * copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in
 * all copies or substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
 * IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
 * FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
 * AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
 * LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
 * OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
 * SOFTWARE.
 *
 * Substantial modifications for Blasphemous.CustomBackgrounds.Gif: the block parser,
 * colour-table handling, LZW expansion and frame composition were rewritten as a
 * strict, allocation-bounded, pure-managed multi-frame decoder. Unity textures, coroutines,
 * callbacks and logging are removed. Permissive zero padding, clipping, guessed
 * timing and ignored malformed data are deliberately not inherited. Failures are
 * structured records. The complete upstream MIT notice is in THIRD-PARTY-NOTICES.txt
 * and is embedded in the built assembly.
 */

using System;
using System.Globalization;

namespace Blasphemous.CustomBackgrounds.Gif;

/// <summary>
/// Pure-managed, strict GIF87a/GIF89a multi-frame decoder and compositor. The caller supplies raw bytes
/// and every budget explicitly. No game engine, drawing library, desktop UI framework, native interop, I/O or logging is used.
/// Each authored image produces one complete top-down row-major RGBA logical-canvas frame. The canvas starts
/// transparent black (0,0,0,0); a GCE transparent raw index skips painting and palette lookup, preserving the
/// prior canvas pixel, and disposal 2 clears its authored rectangle to transparent black. Disposal 3 restores
/// the pre-draw baseline. Delays and loop repetition remain raw authored metadata, not playback policy.
/// </summary>
public static class GifDecoder
{
    /// <summary>
    /// Decodes and composes every authored image in one complete GIF within <paramref name="limits"/>.
    /// Null arguments are programming errors and throw; all content, size and decode
    /// failures return <see cref="GifDecodeResult.Error"/> without a partial frame set.
    /// </summary>
    public static GifDecodeResult Decode(byte[] encodedBytes, GifDecodeLimits limits)
    {
        if (encodedBytes == null)
            throw new ArgumentNullException(nameof(encodedBytes));
        if (limits == null)
            throw new ArgumentNullException(nameof(limits));

        return new Session(encodedBytes, limits).Run();
    }

    private sealed class DecodeAbortException : Exception
    {
        internal GifDecodeError Error { get; }

        internal DecodeAbortException(GifDecodeError error)
            : base(error.Message)
        {
            Error = error;
        }
    }

    private struct PendingGraphicControl
    {
        internal int DelayCentiseconds;
        internal bool HasTransparentIndex;
        internal int TransparentIndex;
        internal int DisposalMethod;
        internal int EncodedOffset;
    }

    private sealed class Session
    {
        // prefix[4096] (8192 bytes) + suffix[4096] + stack[4096].
        private const long LzwScratchBytes = 8192L + 4096L + 4096L;
        private const int MaxTableSize = 4096;

        private readonly byte[] bytes;
        private readonly GifDecodeLimits limits;
        private int position;
        private int imagesSeen;
        internal int currentFrameIndex;
        private GifLoopCount repetition;
        private PendingGraphicControl? pendingControl;
        private readonly System.Collections.Generic.List<GifFrame> decodedFrames = new System.Collections.Generic.List<GifFrame>();
        private int previousDisposal;
        private int previousLeft;
        private int previousTop;
        private int previousWidth;
        private int previousHeight;
        // A disposal-3 restore is either the initial transparent canvas (sentinel)
        // or a private copy of the canvas before that frame was drawn.
        private byte[] restorePixels;
        internal string CurrentImageLabel => "Image " + currentFrameIndex.ToString(CultureInfo.InvariantCulture);

        internal Session(byte[] encodedBytes, GifDecodeLimits decodeLimits)
        {
            bytes = encodedBytes;
            limits = decodeLimits;
        }

        internal GifDecodeResult Run()
        {
            try
            {
                return DecodeCore();
            }
            catch (DecodeAbortException abort)
            {
                return GifDecodeResult.Failure(abort.Error);
            }
            catch (Exception exception)
            {
                // Validation uses DecodeAbortException. This boundary guarantees that an
                // unforeseen runtime/array failure still becomes a concrete structured failure.
                GifDecodeError error = MakeError(
                    GifDecodeFailureKind.DecodeOrCompositionFailed,
                    "UnexpectedDecoderException",
                    "The decoder stopped on an unexpected " + exception.GetType().Name + " at encoded byte offset " + position.ToString(CultureInfo.InvariantCulture) + ": " + exception.Message,
                    position,
                    imagesSeen > 0 ? (int?)(imagesSeen - 1) : null,
                    GifDecodeLimit.None,
                    null,
                    null);
                return GifDecodeResult.Failure(error);
            }
        }

        private GifDecodeResult DecodeCore()
        {
            if ((long)bytes.Length > limits.MaxEncodedInputBytes)
            {
                Exceeded(GifDecodeLimit.EncodedInputBytes, bytes.Length, limits.MaxEncodedInputBytes, null, null);
            }

            ValidateSignature();

            EnsureAvailable(7, "TruncatedLogicalScreenDescriptor", "The logical screen descriptor is incomplete.");
            int descriptorOffset = position;
            int canvasWidth = ReadUInt16();
            int canvasHeight = ReadUInt16();
            int screenPacked = ReadByte();
            ReadByte(); // Logical-screen background colour index. It does not paint the initial canvas.
            ReadByte(); // Pixel aspect ratio.

            if (canvasWidth == 0)
                Malformed("ZeroLogicalScreenWidth", "The logical screen width is zero.", descriptorOffset);
            if (canvasHeight == 0)
                Malformed("ZeroLogicalScreenHeight", "The logical screen height is zero.", descriptorOffset + 2);
            if (canvasWidth > limits.MaxCanvasWidth)
            {
                Exceeded(GifDecodeLimit.CanvasWidth, canvasWidth, limits.MaxCanvasWidth, null, descriptorOffset);
            }
            if (canvasHeight > limits.MaxCanvasHeight)
            {
                Exceeded(GifDecodeLimit.CanvasHeight, canvasHeight, limits.MaxCanvasHeight, null, descriptorOffset + 2);
            }

            int globalPaletteOffset = -1;
            int globalPaletteEntries = 0;
            if ((screenPacked & 0x80) != 0)
            {
                globalPaletteEntries = 1 << ((screenPacked & 0x07) + 1);
                globalPaletteOffset = position;
                EnsureAvailable(globalPaletteEntries * 3, "TruncatedGlobalColorTable", "The global colour table declares " + globalPaletteEntries.ToString(CultureInfo.InvariantCulture) + " entries but the input ends inside the table.");
                position += globalPaletteEntries * 3;
            }

            while (true)
            {
                if (position >= bytes.Length)
                {
                    Malformed("MissingTrailer", "The input ended before the GIF trailer (0x3B); no complete image stream was found.", position);
                }

                int introducerOffset = position;
                byte introducer = (byte)ReadByte();
                if (introducer == 0x3B)
                {
                    if (pendingControl.HasValue)
                    {
                        Malformed("DanglingGraphicControlExtension", "A Graphic Control Extension was not followed by a graphic-rendering block before the trailer.", pendingControl.Value.EncodedOffset);
                    }
                    if (imagesSeen == 0)
                    {
                        Malformed("MissingImage", "The GIF contains no image descriptor.", introducerOffset);
                    }
                    if (position != bytes.Length)
                    {
                        Malformed("TrailingDataAfterTrailer", "The GIF trailer is at byte offset " + introducerOffset.ToString(CultureInfo.InvariantCulture) + ", but " + (bytes.Length - position).ToString(CultureInfo.InvariantCulture) + " trailing byte(s) follow it.", position);
                    }
                    if (decodedFrames.Count == 0)
                    {
                        ComposeFailure("MissingDecodedFrame", "The stream ended without a decoded frame.");
                    }
                    return GifDecodeResult.Success(canvasWidth, canvasHeight, decodedFrames.ToArray(), repetition);
                }

                if (introducer == 0x21)
                {
                    ParseExtension(introducerOffset);
                    continue;
                }

                if (introducer == 0x2C)
                {
                    ParseImage(
                        canvasWidth,
                        canvasHeight,
                        globalPaletteOffset,
                        globalPaletteEntries,
                        introducerOffset);
                    continue;
                }

                Malformed("UnknownBlockIntroducer", "Expected an extension (0x21), image descriptor (0x2C), or trailer (0x3B), but found 0x" + introducer.ToString("X2", CultureInfo.InvariantCulture) + ".", introducerOffset);
            }
        }

        private void ValidateSignature()
        {
            if (bytes.Length < 6)
            {
                Abort(
                    GifDecodeFailureKind.InvalidOrUnsupportedSignature,
                    "IncompleteSignature",
                    "The input has " + bytes.Length.ToString(CultureInfo.InvariantCulture) + " byte(s); a complete GIF87a or GIF89a signature needs 6.",
                    0,
                    null);
            }

            bool gif87a = bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F'
                && bytes[3] == (byte)'8' && bytes[4] == (byte)'7' && bytes[5] == (byte)'a';
            bool gif89a = bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F'
                && bytes[3] == (byte)'8' && bytes[4] == (byte)'9' && bytes[5] == (byte)'a';
            if (!gif87a && !gif89a)
            {
                Abort(
                    GifDecodeFailureKind.InvalidOrUnsupportedSignature,
                    "InvalidOrUnsupportedSignature",
                    "The first six bytes are not the supported ASCII signature GIF87a or GIF89a (bytes 0x"
                        + bytes[0].ToString("X2", CultureInfo.InvariantCulture) + " 0x"
                        + bytes[1].ToString("X2", CultureInfo.InvariantCulture) + " 0x"
                        + bytes[2].ToString("X2", CultureInfo.InvariantCulture) + " 0x"
                        + bytes[3].ToString("X2", CultureInfo.InvariantCulture) + " 0x"
                        + bytes[4].ToString("X2", CultureInfo.InvariantCulture) + " 0x"
                        + bytes[5].ToString("X2", CultureInfo.InvariantCulture) + ").",
                    0,
                    null);
            }
            position = 6;
        }

        private void ParseExtension(int introducerOffset)
        {
            if (position >= bytes.Length)
                Malformed("TruncatedExtensionLabel", "The extension introducer at byte " + introducerOffset.ToString(CultureInfo.InvariantCulture) + " has no label.", position);

            int labelOffset = position;
            byte label = (byte)ReadByte();
            switch (label)
            {
                case 0xF9:
                    ParseGraphicControlExtension(labelOffset);
                    return;
                case 0xFF:
                    ParseApplicationExtension(labelOffset);
                    return;
                case 0xFE:
                    SkipSubBlocks("TruncatedCommentExtension", "The comment extension ends inside a sub-block or lacks its zero terminator.");
                    return;
                case 0x01:
                    Abort(
                        GifDecodeFailureKind.UnsupportedFeature,
                        "PlainTextExtensionUnsupported",
                        "A Plain Text Extension (0x01) was found at byte offset " + labelOffset.ToString(CultureInfo.InvariantCulture) + "; plain-text rendering is not supported by this raster decoder.",
                        labelOffset,
                        imagesSeen > 0 ? (int?)(imagesSeen - 1) : null);
                    return;
                default:
                    // Unknown extensions have the generic data-sub-block grammar. Validate the
                    // complete framing rather than silently accepting a truncated tail.
                    SkipSubBlocks("TruncatedUnknownExtension", "The unknown extension label 0x" + label.ToString("X2", CultureInfo.InvariantCulture) + " has an invalid or truncated sub-block sequence.");
                    return;
            }
        }

        private void ParseGraphicControlExtension(int labelOffset)
        {
            EnsureAvailable(1, "TruncatedGraphicControlExtension", "The Graphic Control Extension has no block-size byte.");
            int size = ReadByte();
            if (size != 4)
            {
                Malformed("InvalidGraphicControlBlockSize", "A Graphic Control Extension block size must be 4, but was " + size.ToString(CultureInfo.InvariantCulture) + ".", labelOffset + 1);
            }
            EnsureAvailable(5, "TruncatedGraphicControlExtension", "The Graphic Control Extension must contain four data bytes and a zero terminator.");
            int packed = ReadByte();
            int delayLow = ReadByte();
            int delayHigh = ReadByte();
            int transparentIndex = ReadByte();
            int terminator = ReadByte();

            if ((packed & 0xE0) != 0)
            {
                Malformed("ReservedGraphicControlBits", "The Graphic Control Extension packed byte 0x" + packed.ToString("X2", CultureInfo.InvariantCulture) + " sets reserved bits 7..5.", labelOffset + 2);
            }
            int disposal = (packed >> 2) & 0x07;
            if (disposal > 3)
            {
                Malformed("ReservedDisposalMethod", "The Graphic Control Extension declares reserved disposal method " + disposal.ToString(CultureInfo.InvariantCulture) + "; only 0..3 are defined.", labelOffset + 2);
            }
            if (terminator != 0)
            {
                Malformed("MissingGraphicControlTerminator", "The Graphic Control Extension terminator must be 0x00, but was 0x" + terminator.ToString("X2", CultureInfo.InvariantCulture) + ".", labelOffset + 6);
            }
            if (pendingControl.HasValue)
            {
                Malformed("DuplicateGraphicControlExtension", "A second Graphic Control Extension appeared before the preceding one at byte " + pendingControl.Value.EncodedOffset.ToString(CultureInfo.InvariantCulture) + " was consumed by an image.", labelOffset);
            }

            pendingControl = new PendingGraphicControl
            {
                DelayCentiseconds = delayLow | (delayHigh << 8),
                HasTransparentIndex = (packed & 0x01) != 0,
                TransparentIndex = transparentIndex,
                DisposalMethod = disposal,
                EncodedOffset = labelOffset
            };
        }

        private void ParseApplicationExtension(int labelOffset)
        {
            EnsureAvailable(1, "TruncatedApplicationExtension", "The application extension has no block-size byte.");
            int sizeOffset = position;
            int size = ReadByte();
            if (size != 11)
            {
                Malformed("InvalidApplicationExtensionHeaderSize", "An application extension identifier block must be 11 bytes, but declares " + size.ToString(CultureInfo.InvariantCulture) + ".", sizeOffset);
            }
            EnsureAvailable(11, "TruncatedApplicationExtensionIdentifier", "The application extension must contain its complete 11-byte identifier.");
            int identifierOffset = position;
            bool netscape = MatchesAscii(identifierOffset, "NETSCAPE2.0");
            bool animexts = MatchesAscii(identifierOffset, "ANIMEXTS1.0");
            position += 11;

            if (!netscape && !animexts)
            {
                SkipSubBlocks("TruncatedApplicationExtension", "The unrecognized application extension at byte " + labelOffset.ToString(CultureInfo.InvariantCulture) + " has an invalid or truncated sub-block sequence.");
                return;
            }

            bool sawLoopSubBlock = false;
            while (true)
            {
                EnsureAvailable(1, "TruncatedLoopExtension", "The loop application extension lacks a complete sub-block sequence and zero terminator.");
                int blockOffset = position;
                int subBlockSize = ReadByte();
                if (subBlockSize == 0)
                    break;
                EnsureAvailable(subBlockSize, "TruncatedLoopExtension", "A loop extension sub-block declares " + subBlockSize.ToString(CultureInfo.InvariantCulture) + " byte(s), but the input ends inside it.");

                int subBlockOffset = position;
                if (subBlockSize == 3 && bytes[subBlockOffset] == 1)
                {
                    if (sawLoopSubBlock)
                    {
                        Malformed("DuplicateLoopSubBlock", "The recognized loop extension contains more than one loop-count sub-block.", blockOffset);
                    }
                    if (repetition.IsPresent)
                    {
                        Malformed("DuplicateLoopExtension", "A second NETSCAPE2.0/ANIMEXTS1.0 loop-count extension was found at byte " + labelOffset.ToString(CultureInfo.InvariantCulture) + ".", labelOffset);
                    }
                    int rawCount = bytes[subBlockOffset + 1] | (bytes[subBlockOffset + 2] << 8);
                    repetition = new GifLoopCount(rawCount);
                    sawLoopSubBlock = true;
                }
                position += subBlockSize;
            }

            if (!sawLoopSubBlock)
            {
                Malformed("MissingLoopSubBlock", "The recognized " + (netscape ? "NETSCAPE2.0" : "ANIMEXTS1.0") + " extension at byte " + labelOffset.ToString(CultureInfo.InvariantCulture) + " contains no 3-byte loop-count sub-block with identifier 1.", labelOffset);
            }
        }

        private void SkipSubBlocks(string cause, string message)
        {
            while (true)
            {
                if (position >= bytes.Length)
                    Malformed(cause, message, position);
                int lengthOffset = position;
                int length = ReadByte();
                if (length == 0)
                    return;
                if ((long)position + length > bytes.Length)
                    Malformed(cause, message + " Sub-block at byte " + lengthOffset.ToString(CultureInfo.InvariantCulture) + " declares " + length.ToString(CultureInfo.InvariantCulture) + " byte(s), with only " + (bytes.Length - position).ToString(CultureInfo.InvariantCulture) + " remaining.", lengthOffset);
                position += length;
            }
        }

        private GifFrame ParseImage(
            int canvasWidth,
            int canvasHeight,
            int globalPaletteOffset,
            int globalPaletteEntries,
            int introducerOffset)
        {
            int frameIndex = imagesSeen;
            imagesSeen++;
            currentFrameIndex = frameIndex;
            if (imagesSeen > limits.MaxFrameCount)
            {
                Exceeded(GifDecodeLimit.FrameCount, imagesSeen, limits.MaxFrameCount, frameIndex, introducerOffset);
            }
            string imageLabel = "Image " + frameIndex.ToString(CultureInfo.InvariantCulture);

            EnsureAvailable(9, "TruncatedImageDescriptor", "The image descriptor after the separator at byte " + introducerOffset.ToString(CultureInfo.InvariantCulture) + " is incomplete.");
            int imageLeft = ReadUInt16();
            int imageTop = ReadUInt16();
            int imageWidth = ReadUInt16();
            int imageHeight = ReadUInt16();
            int packed = ReadByte();

            if ((packed & 0x18) != 0)
            {
                Malformed("ReservedImageDescriptorBits", "The image descriptor packed byte 0x" + packed.ToString("X2", CultureInfo.InvariantCulture) + " sets reserved bits 4..3.", position - 1);
            }
            bool hasLocalPalette = (packed & 0x80) != 0;
            bool interlaced = (packed & 0x40) != 0;
            int paletteOffset;
            int paletteEntries;
            if (hasLocalPalette)
            {
                paletteEntries = 1 << ((packed & 0x07) + 1);
                paletteOffset = position;
                EnsureAvailable(paletteEntries * 3, "TruncatedLocalColorTable", "The local colour table declares " + paletteEntries.ToString(CultureInfo.InvariantCulture) + " entries but the input ends inside the table.");
                position += paletteEntries * 3;
            }
            else
            {
                paletteOffset = globalPaletteOffset;
                paletteEntries = globalPaletteEntries;
            }

            if (imageWidth == 0 || imageHeight == 0)
            {
                ComposeFailure(
                    "InvalidFrameDimensions",
                    imageLabel + " declares an empty " + imageWidth.ToString(CultureInfo.InvariantCulture) + "x" + imageHeight.ToString(CultureInfo.InvariantCulture) + " frame rectangle.",
                    position,
                    frameIndex);
            }
            if ((long)imageLeft + imageWidth > canvasWidth || (long)imageTop + imageHeight > canvasHeight)
            {
                ComposeFailure(
                    "FrameRectangleOutsideCanvas",
                    imageLabel + " rectangle left=" + imageLeft.ToString(CultureInfo.InvariantCulture) + ", top=" + imageTop.ToString(CultureInfo.InvariantCulture) + ", width=" + imageWidth.ToString(CultureInfo.InvariantCulture) + ", height=" + imageHeight.ToString(CultureInfo.InvariantCulture) + " extends outside logical canvas " + canvasWidth.ToString(CultureInfo.InvariantCulture) + "x" + canvasHeight.ToString(CultureInfo.InvariantCulture) + "; clipping is not performed.",
                    introducerOffset + 1,
                    frameIndex);
            }
            if (paletteOffset < 0 || paletteEntries <= 0)
            {
                ComposeFailure(
                    "MissingColorTable",
                    imageLabel + " has no local colour table and the GIF declares no global colour table; palette entries cannot be resolved.",
                    introducerOffset,
                    frameIndex);
            }

            EnsureAvailable(1, "TruncatedImageData", imageLabel + " ends before its LZW minimum-code-size byte.");
            int minimumCodeSizeOffset = position;
            int minimumCodeSize = ReadByte();
            if (minimumCodeSize < 2 || minimumCodeSize > 8)
            {
                Malformed(
                    "InvalidLzwMinimumCodeSize",
                    imageLabel + " declares LZW minimum code size " + minimumCodeSize.ToString(CultureInfo.InvariantCulture) + "; GIF raster data requires 2..8 (no clamping is applied).",
                    minimumCodeSizeOffset);
            }

            int dataStart = position;
            int scan = position;
            int dataBytes = 0;
            while (true)
            {
                if (scan >= bytes.Length)
                {
                    Malformed("TruncatedImageData", imageLabel + " data sub-blocks are not terminated by a zero-length block before the input ends.", scan);
                }
                int lengthOffset = scan;
                int subBlockLength = bytes[scan++];
                if (subBlockLength == 0)
                    break;
                if ((long)scan + subBlockLength > bytes.Length)
                {
                    Malformed(
                        "TruncatedImageData",
                        imageLabel + " data sub-block at byte " + lengthOffset.ToString(CultureInfo.InvariantCulture) + " declares " + subBlockLength.ToString(CultureInfo.InvariantCulture) + " byte(s), with only " + (bytes.Length - scan).ToString(CultureInfo.InvariantCulture) + " remaining.",
                        lengthOffset);
                }
                scan += subBlockLength;
                dataBytes += subBlockLength;
            }
            position = scan;

            int disposalMethod = pendingControl.HasValue ? pendingControl.Value.DisposalMethod : 0;

            // Account for every already-retained immutable output, any live disposal-3
            // restore copy, this frame's new output (and, for disposal 3, its pre-draw
            // restore copy), the palette-index raster and fixed LZW tables. Saturating
            // wide arithmetic rejects an over-budget or non-representable projection
            // before acquiring an over-budget buffer.
            long canvasBytesWide = (long)canvasWidth * (long)canvasHeight * 4L;
            long indexBytesWide = (long)imageWidth * (long)imageHeight;
            long projectedDecodedBytes = SaturatingMultiply(canvasBytesWide, frameIndex);
            if (restorePixels != null)
                projectedDecodedBytes = SaturatingAdd(projectedDecodedBytes, canvasBytesWide);
            projectedDecodedBytes = SaturatingAdd(projectedDecodedBytes, canvasBytesWide);
            if (disposalMethod == 3 && frameIndex > 0 && previousDisposal != 3)
                projectedDecodedBytes = SaturatingAdd(projectedDecodedBytes, canvasBytesWide);
            projectedDecodedBytes = SaturatingAdd(projectedDecodedBytes, indexBytesWide);
            projectedDecodedBytes = SaturatingAdd(projectedDecodedBytes, LzwScratchBytes);
            if (projectedDecodedBytes > limits.MaxDecodedMemoryBytes)
            {
                Exceeded(GifDecodeLimit.DecodedMemoryBytes, projectedDecodedBytes, limits.MaxDecodedMemoryBytes, frameIndex, dataStart);
            }
            if (canvasBytesWide > int.MaxValue || indexBytesWide > int.MaxValue)
            {
                ComposeFailure(
                    "DecodedBufferNotRepresentable",
                    "The projected buffers fit the explicit memory budget (" + projectedDecodedBytes.ToString(CultureInfo.InvariantCulture) + " bytes) but exceed this runtime's single-array limit: RGBA canvas needs " + canvasBytesWide.ToString(CultureInfo.InvariantCulture) + " bytes and palette indices need " + indexBytesWide.ToString(CultureInfo.InvariantCulture) + " bytes.",
                    dataStart,
                    frameIndex);
            }

            int canvasByteCount = (int)canvasBytesWide;
            int indexByteCount = (int)indexBytesWide;
            byte[] rgbaPixels;
            byte[] indices;
            byte[] nextRestorePixels = null;
            try
            {
                if (frameIndex == 0)
                {
                    // The initial canvas is transparent black: RGBA (0,0,0,0).
                    rgbaPixels = new byte[canvasByteCount];
                }
                else if (previousDisposal == 3)
                {
                    if (restorePixels == null)
                    {
                        // Disposal 3 on the first frame restores the transparent initial canvas.
                        rgbaPixels = new byte[canvasByteCount];
                    }
                    else
                    {
                        rgbaPixels = (byte[])restorePixels.Clone();
                        if (disposalMethod == 3)
                            nextRestorePixels = restorePixels;
                    }
                }
                else if (disposalMethod == 3)
                {
                    // Keep the pre-draw baseline private from both the exposed frame
                    // and the working output that this frame will overwrite.
                    byte[] baselineSnapshot = decodedFrames[frameIndex - 1].CopyRgbaPixels();
                    if (previousDisposal == 2)
                        ClearRectangle(baselineSnapshot, canvasWidth, previousLeft, previousTop, previousWidth, previousHeight);
                    rgbaPixels = (byte[])baselineSnapshot.Clone();
                    nextRestorePixels = baselineSnapshot;
                }
                else
                {
                    rgbaPixels = decodedFrames[frameIndex - 1].CopyRgbaPixels();
                    if (previousDisposal == 2)
                        ClearRectangle(rgbaPixels, canvasWidth, previousLeft, previousTop, previousWidth, previousHeight);
                }
                indices = new byte[indexByteCount];
            }
            catch (OutOfMemoryException exception)
            {
                ComposeFailure(
                    "DecodedBufferAllocationFailed",
                    "The explicit memory budget allowed " + projectedDecodedBytes.ToString(CultureInfo.InvariantCulture) + " projected bytes, but acquiring the " + canvasByteCount.ToString(CultureInfo.InvariantCulture) + "-byte RGBA/output/restore canvas buffer(s) and " + indexByteCount.ToString(CultureInfo.InvariantCulture) + "-byte index buffer failed: " + exception.Message,
                    dataStart,
                    frameIndex);
                throw;
            }

            DecodeLzw(indices, dataStart, dataBytes, minimumCodeSize, imageWidth, imageHeight, interlaced);
            Compose(rgbaPixels, canvasWidth, canvasHeight, indices, imageLeft, imageTop, imageWidth, imageHeight, paletteOffset, paletteEntries);

            GifFrameDelay delay = GifFrameDelay.Absent;
            if (pendingControl.HasValue)
            {
                delay = new GifFrameDelay(pendingControl.Value.DelayCentiseconds);
            }
            pendingControl = null;
            GifFrame frame = new GifFrame(frameIndex, canvasWidth, canvasHeight, rgbaPixels, delay);
            decodedFrames.Add(frame);
            previousDisposal = disposalMethod;
            previousLeft = imageLeft;
            previousTop = imageTop;
            previousWidth = imageWidth;
            previousHeight = imageHeight;
            restorePixels = nextRestorePixels;
            return frame;
        }

        private static long SaturatingAdd(long left, long right)
        {
            return left > long.MaxValue - right ? long.MaxValue : left + right;
        }

        private static long SaturatingMultiply(long left, long right)
        {
            if (left == 0 || right == 0)
                return 0;
            return left > long.MaxValue / right ? long.MaxValue : left * right;
        }

        private static void ClearRectangle(byte[] canvas, int canvasWidth, int left, int top, int width, int height)
        {
            int rowBytes = checked(width * 4);
            for (int row = 0; row < height; row++)
            {
                int start = checked((int)(((long)(top + row) * canvasWidth + left) * 4L));
                Array.Clear(canvas, start, rowBytes);
            }
        }

        private void DecodeLzw(
            byte[] indices,
            int dataStart,
            int dataBytes,
            int minimumCodeSize,
            int imageWidth,
            int imageHeight,
            bool interlaced)
        {
            ushort[] prefix;
            byte[] suffix;
            byte[] stack;
            try
            {
                prefix = new ushort[MaxTableSize];
                suffix = new byte[MaxTableSize];
                stack = new byte[MaxTableSize];
            }
            catch (OutOfMemoryException exception)
            {
                ComposeFailure(
                    "LzwScratchAllocationFailed",
                    "The explicit memory budget allowed the fixed " + LzwScratchBytes.ToString(CultureInfo.InvariantCulture) + "-byte LZW scratch tables, but acquiring them failed: " + exception.Message,
                    dataStart,
                    currentFrameIndex);
                throw;
            }

            int clearCode = 1 << minimumCodeSize;
            int endCode = clearCode + 1;
            for (int literal = 0; literal < clearCode; literal++)
                suffix[literal] = (byte)literal;

            int codeSize = minimumCodeSize + 1;
            int nextCode = endCode + 1;
            int oldCode = -1;
            byte oldFirst = 0;
            bool reachedEndOfInformation = false;
            BitCodeReader reader = new BitCodeReader(bytes, dataStart);
            IndexWriter writer = new IndexWriter(this, indices, imageWidth, imageHeight, interlaced, dataStart, dataBytes);

            while (true)
            {
                int code;
                if (!reader.TryReadCode(codeSize, out code))
                {
                    if (!reachedEndOfInformation)
                    {
                        ComposeFailure(
                            "LzwTruncatedData",
                            CurrentImageLabel + " LZW data ended at encoded byte offset " + reader.EncodedOffset.ToString(CultureInfo.InvariantCulture) + " after " + writer.Count.ToString(CultureInfo.InvariantCulture) + " of " + writer.ExpectedCount.ToString(CultureInfo.InvariantCulture) + " pixel(s), without an end-of-information code.",
                            reader.EncodedOffset,
                            currentFrameIndex);
                    }
                    break;
                }

                if (code == clearCode)
                {
                    codeSize = minimumCodeSize + 1;
                    nextCode = endCode + 1;
                    oldCode = -1;
                    continue;
                }
                if (code == endCode)
                {
                    reachedEndOfInformation = true;
                    break;
                }
                if (oldCode < 0)
                {
                    if (code >= clearCode)
                    {
                        LzwFailure(
                            "LzwInvalidFirstCode",
                            "The first non-clear LZW code after reset is " + code.ToString(CultureInfo.InvariantCulture) + " at encoded byte offset " + reader.EncodedOffset.ToString(CultureInfo.InvariantCulture) + "; a literal below clear code " + clearCode.ToString(CultureInfo.InvariantCulture) + " is required.",
                            reader.EncodedOffset,
                            code,
                            clearCode - 1);
                    }
                    writer.Write((byte)code);
                    oldCode = code;
                    oldFirst = (byte)code;
                    continue;
                }

                int stackTop = 0;
                int incomingCode = code;
                byte newFirst = 0;
                if (code == nextCode)
                {
                    // KwKwK: the new entry is the previous sequence plus its first byte.
                    if (nextCode >= MaxTableSize || stackTop >= stack.Length)
                        LzwFailure("LzwInvalidCode", "The LZW KwKwK code " + code.ToString(CultureInfo.InvariantCulture) + " cannot be represented in the 4096-entry table at encoded byte offset " + reader.EncodedOffset.ToString(CultureInfo.InvariantCulture) + ".", reader.EncodedOffset, code, nextCode - 1);
                    stack[stackTop++] = oldFirst;
                    int current = oldCode;
                    while (current >= clearCode)
                    {
                        if (current >= nextCode || stackTop >= stack.Length)
                            LzwFailure("LzwInvalidPrefixChain", "The LZW prefix chain for code " + oldCode.ToString(CultureInfo.InvariantCulture) + " is invalid or cyclic at encoded byte offset " + reader.EncodedOffset.ToString(CultureInfo.InvariantCulture) + ".", reader.EncodedOffset, oldCode, nextCode - 1);
                        stack[stackTop++] = suffix[current];
                        current = prefix[current];
                    }
                    if (current < 0 || current >= clearCode || stackTop >= stack.Length)
                        LzwFailure("LzwInvalidPrefixChain", "The LZW prefix chain for code " + oldCode.ToString(CultureInfo.InvariantCulture) + " does not end in a literal.", reader.EncodedOffset, oldCode, clearCode - 1);
                    stack[stackTop++] = (byte)current;
                    newFirst = (byte)current;
                }
                else if (code < nextCode)
                {
                    int current = code;
                    while (current >= clearCode)
                    {
                        if (current >= nextCode || stackTop >= stack.Length)
                            LzwFailure("LzwInvalidPrefixChain", "The LZW prefix chain for code " + code.ToString(CultureInfo.InvariantCulture) + " is invalid or cyclic at encoded byte offset " + reader.EncodedOffset.ToString(CultureInfo.InvariantCulture) + ".", reader.EncodedOffset, code, nextCode - 1);
                        stack[stackTop++] = suffix[current];
                        current = prefix[current];
                    }
                    if (current < 0 || current >= clearCode || stackTop >= stack.Length)
                        LzwFailure("LzwInvalidPrefixChain", "The LZW prefix chain for code " + code.ToString(CultureInfo.InvariantCulture) + " does not end in a literal.", reader.EncodedOffset, code, clearCode - 1);
                    stack[stackTop++] = (byte)current;
                    newFirst = (byte)current;
                }
                else
                {
                    LzwFailure(
                        "LzwCodeOutOfRange",
                        CurrentImageLabel + " read undefined LZW code " + code.ToString(CultureInfo.InvariantCulture) + " at encoded byte offset " + reader.EncodedOffset.ToString(CultureInfo.InvariantCulture) + "; the next dictionary slot is " + nextCode.ToString(CultureInfo.InvariantCulture) + ", so codes above " + (nextCode - 1).ToString(CultureInfo.InvariantCulture) + " are invalid.",
                        reader.EncodedOffset,
                        code,
                        nextCode - 1);
                }

                while (stackTop > 0)
                    writer.Write(stack[--stackTop]);

                if (nextCode < MaxTableSize)
                {
                    prefix[nextCode] = (ushort)oldCode;
                    suffix[nextCode] = newFirst;
                    nextCode++;
                    if (nextCode == (1 << codeSize) && codeSize < 12)
                        codeSize++;
                }
                oldCode = incomingCode;
                oldFirst = newFirst;
            }

            if (!reachedEndOfInformation)
            {
                ComposeFailure("LzwMissingEndCode", CurrentImageLabel + " LZW decoding stopped without an end-of-information code.", dataStart, currentFrameIndex);
            }
            ValidateImageDataEndsImmediatelyAfterEndCode(reader);
            if (writer.Count != writer.ExpectedCount)
            {
                ComposeFailure(
                    "LzwDecodedPixelCountMismatch",
                    CurrentImageLabel + " LZW data reached its end-of-information code after " + writer.Count.ToString(CultureInfo.InvariantCulture) + " pixel(s); the " + imageWidth.ToString(CultureInfo.InvariantCulture) + "x" + imageHeight.ToString(CultureInfo.InvariantCulture) + " image requires exactly " + writer.ExpectedCount.ToString(CultureInfo.InvariantCulture) + ".",
                    reader.EncodedOffset,
                    currentFrameIndex);
            }
        }

        private void ValidateImageDataEndsImmediatelyAfterEndCode(BitCodeReader reader)
        {
            // EOI ends the code stream, not merely the pixels this decoder happens to
            // need. Its final byte may have zero padding bits, but no nonzero padding,
            // complete unread data bytes or further image-data sub-blocks are ignored.
            if (reader.UnusedPaddingBitValue != 0)
            {
                int paddingOffset = reader.EncodedOffset - 1;
                Malformed(
                    "LzwNonZeroPaddingBits",
                    CurrentImageLabel + " LZW end-of-information code at encoded byte offset " + paddingOffset.ToString(CultureInfo.InvariantCulture) + " leaves " + reader.UnusedPaddingBitCount.ToString(CultureInfo.InvariantCulture) + " unused padding bit(s) with nonzero value 0x" + reader.UnusedPaddingBitValue.ToString("X2", CultureInfo.InvariantCulture) + " in the final data byte; GIF LZW padding bits must be zero.",
                    paddingOffset);
            }
            if (reader.UnconsumedBytesInCurrentSubBlock != 0)
            {
                int trailingOffset = reader.EncodedOffset;
                Malformed(
                    "LzwDataAfterEndCode",
                    CurrentImageLabel + " LZW end-of-information code was decoded, but " + reader.UnconsumedBytesInCurrentSubBlock.ToString(CultureInfo.InvariantCulture) + " complete unread data byte(s) remain in the current image-data sub-block at encoded byte offset " + trailingOffset.ToString(CultureInfo.InvariantCulture) + "; excess LZW data is not ignored.",
                    trailingOffset);
            }
            int nextBlockOffset = reader.EncodedOffset;
            if (nextBlockOffset >= bytes.Length || bytes[nextBlockOffset] != 0)
            {
                string found = nextBlockOffset >= bytes.Length
                    ? "the end of input"
                    : "another sub-block whose length byte is 0x" + bytes[nextBlockOffset].ToString("X2", CultureInfo.InvariantCulture);
                Malformed(
                    "LzwExtraSubBlockAfterEndCode",
                    CurrentImageLabel + " LZW end-of-information code was decoded, but the image-data stream continues at encoded byte offset " + nextBlockOffset.ToString(CultureInfo.InvariantCulture) + " with " + found + " instead of the zero-length terminator; excess LZW sub-blocks are not ignored.",
                    nextBlockOffset);
            }
        }

        private void Compose(
            byte[] rgbaPixels,
            int canvasWidth,
            int canvasHeight,
            byte[] indices,
            int imageLeft,
            int imageTop,
            int imageWidth,
            int imageHeight,
            int paletteOffset,
            int paletteEntries)
        {
            int transparentIndex = -1;
            if (pendingControl.HasValue && pendingControl.Value.HasTransparentIndex)
                transparentIndex = pendingControl.Value.TransparentIndex;

            for (int row = 0; row < imageHeight; row++)
            {
                int destinationRowBase = ((imageTop + row) * canvasWidth + imageLeft) * 4;
                int sourceRowBase = row * imageWidth;
                for (int column = 0; column < imageWidth; column++)
                {
                    int paletteIndex = indices[sourceRowBase + column];
                    if (transparentIndex >= 0 && paletteIndex == transparentIndex)
                        continue; // The initial canvas is transparent black; no colour is blended or guessed.
                    if (paletteIndex >= paletteEntries)
                    {
                        ComposeFailure(
                            "PaletteIndexOutOfRange",
                            CurrentImageLabel + " pixel at frame column " + column.ToString(CultureInfo.InvariantCulture) + ", row " + row.ToString(CultureInfo.InvariantCulture) + " has colour-table index " + paletteIndex.ToString(CultureInfo.InvariantCulture) + "; the active palette has only " + paletteEntries.ToString(CultureInfo.InvariantCulture) + " entries.",
                            paletteOffset,
                            currentFrameIndex);
                    }
                    int paletteByte = paletteOffset + paletteIndex * 3;
                    int destination = destinationRowBase + column * 4;
                    rgbaPixels[destination] = bytes[paletteByte];
                    rgbaPixels[destination + 1] = bytes[paletteByte + 1];
                    rgbaPixels[destination + 2] = bytes[paletteByte + 2];
                    rgbaPixels[destination + 3] = 255;
                }
            }
        }

        private bool MatchesAscii(int offset, string expected)
        {
            if (offset < 0 || offset + expected.Length > bytes.Length)
                return false;
            for (int index = 0; index < expected.Length; index++)
            {
                if (bytes[offset + index] != (byte)expected[index])
                    return false;
            }
            return true;
        }

        private void EnsureAvailable(int count, string cause, string message)
        {
            if (count < 0 || (long)position + count > bytes.Length)
                Malformed(cause, message, position);
        }

        private int ReadByte()
        {
            return bytes[position++];
        }

        private int ReadUInt16()
        {
            int low = bytes[position++];
            int high = bytes[position++];
            return low | (high << 8);
        }

        private void Malformed(string cause, string message, int offset)
        {
            Abort(GifDecodeFailureKind.MalformedStructureOrImage, cause, message, offset, imagesSeen > 0 ? (int?)(imagesSeen - 1) : null);
        }

        private void ComposeFailure(string cause, string message)
        {
            Abort(GifDecodeFailureKind.DecodeOrCompositionFailed, cause, message, null, imagesSeen > 0 ? (int?)(imagesSeen - 1) : null);
        }

        private void ComposeFailure(string cause, string message, int offset, int frameIndex)
        {
            Abort(GifDecodeFailureKind.DecodeOrCompositionFailed, cause, message, offset, frameIndex);
        }

        private void LzwFailure(string cause, string message, int offset, long observed, long allowed)
        {
            Abort(GifDecodeFailureKind.DecodeOrCompositionFailed, cause, message, offset, currentFrameIndex, GifDecodeLimit.None, observed, allowed);
        }

        internal void Abort(GifDecodeFailureKind kind, string cause, string message, int? offset, int? frameIndex)
        {
            Abort(kind, cause, message, offset, frameIndex, GifDecodeLimit.None, null, null);
        }

        internal void Abort(
            GifDecodeFailureKind kind,
            string cause,
            string message,
            int? offset,
            int? frameIndex,
            GifDecodeLimit limit,
            long? observed,
            long? allowed)
        {
            throw new DecodeAbortException(MakeError(kind, cause, message, offset, frameIndex, limit, observed, allowed));
        }

        private static GifDecodeError MakeError(
            GifDecodeFailureKind kind,
            string cause,
            string message,
            int? offset,
            int? frameIndex,
            GifDecodeLimit limit,
            long? observed,
            long? allowed)
        {
            return new GifDecodeError(kind, cause, message, offset, frameIndex, limit, observed, allowed);
        }

        private void Exceeded(GifDecodeLimit limit, long observed, long allowed, int? frameIndex, int? offset)
        {
            string name = "Max" + limit;
            string location = offset.HasValue ? " at encoded byte offset " + offset.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
            Abort(
                GifDecodeFailureKind.BudgetExceeded,
                limit + "Exceeded",
                "The explicit development/caller budget " + name + " is " + allowed.ToString(CultureInfo.InvariantCulture) + ", but the observed value is " + observed.ToString(CultureInfo.InvariantCulture) + location + ". The operation was rejected before acquiring the over-budget output/working buffer.",
                offset,
                frameIndex,
                limit,
                observed,
                allowed);
        }
    }

    private sealed class IndexWriter
    {
        private readonly Session owner;
        private readonly byte[] indices;
        private readonly int width;
        private readonly int height;
        private readonly bool interlaced;
        private readonly int dataStart;
        private readonly int dataBytes;

        internal int Count { get; private set; }
        internal int ExpectedCount { get; }

        internal IndexWriter(Session session, byte[] output, int imageWidth, int imageHeight, bool isInterlaced, int encodedDataStart, int encodedDataBytes)
        {
            owner = session;
            indices = output;
            width = imageWidth;
            height = imageHeight;
            interlaced = isInterlaced;
            dataStart = encodedDataStart;
            dataBytes = encodedDataBytes;
            ExpectedCount = checked(imageWidth * imageHeight);
        }

        internal void Write(byte value)
        {
            if (Count >= ExpectedCount)
            {
                owner.Abort(
                    GifDecodeFailureKind.DecodeOrCompositionFailed,
                    "LzwOutputOverflow",
                    owner.CurrentImageLabel + " LZW output exceeded its expected " + ExpectedCount.ToString(CultureInfo.InvariantCulture) + " pixel(s) (palette index " + value.ToString(CultureInfo.InvariantCulture) + " at encoded data starting " + dataStart.ToString(CultureInfo.InvariantCulture) + ", " + dataBytes.ToString(CultureInfo.InvariantCulture) + " data byte(s)); extra pixels are not silently discarded.",
                    dataStart,
                    owner.currentFrameIndex);
            }

            int outputRow = Count / width;
            int column = Count % width;
            if (interlaced)
                outputRow = MapInterlacedRow(outputRow, height);
            if (outputRow < 0 || outputRow >= height || column < 0 || column >= width)
            {
                owner.Abort(
                    GifDecodeFailureKind.DecodeOrCompositionFailed,
                    "IndexPlacementOutOfRange",
                    owner.CurrentImageLabel + " LZW output pixel " + Count.ToString(CultureInfo.InvariantCulture) + " mapped outside its " + width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture) + " index image.",
                    dataStart,
                    owner.currentFrameIndex);
            }
            indices[outputRow * width + column] = value;
            Count++;
        }

        private static int MapInterlacedRow(int sourceRow, int imageHeight)
        {
            // GIF interlacing stores row ordinal -> actual top-down row as these four passes.
            // Each pass is contiguous in stored order. Compute its row count without allocating:
            // pass 0 starts at row 0/step 8, pass 1 at 4/8, pass 2 at 2/4, pass 3 at 1/2.
            if (imageHeight < 1)
                return -1;
            int passRows = ((imageHeight - 1) / 8) + 1;
            if (sourceRow < passRows)
                return sourceRow * 8;
            sourceRow -= passRows;
            if (imageHeight > 4)
            {
                passRows = ((imageHeight - 5) / 8) + 1;
                if (sourceRow < passRows)
                    return 4 + sourceRow * 8;
                sourceRow -= passRows;
            }
            if (imageHeight > 2)
            {
                passRows = ((imageHeight - 3) / 4) + 1;
                if (sourceRow < passRows)
                    return 2 + sourceRow * 4;
                sourceRow -= passRows;
            }
            passRows = imageHeight / 2;
            if (sourceRow < passRows)
                return 1 + sourceRow * 2;
            return -1;
        }
    }

    private sealed class BitCodeReader
    {
        private readonly byte[] bytes;
        private int offset;
        private int remainingInSubBlock;
        private int accumulator;
        private int bitsInAccumulator;

        internal int EncodedOffset => offset;
        internal int UnconsumedBytesInCurrentSubBlock => remainingInSubBlock;
        internal int UnusedPaddingBitCount => bitsInAccumulator;
        internal int UnusedPaddingBitValue => accumulator & ((1 << bitsInAccumulator) - 1);

        internal BitCodeReader(byte[] encodedBytes, int firstSubBlockLengthOffset)
        {
            bytes = encodedBytes;
            offset = firstSubBlockLengthOffset;
        }

        internal bool TryReadCode(int codeSize, out int code)
        {
            while (bitsInAccumulator < codeSize)
            {
                if (remainingInSubBlock == 0)
                {
                    if (offset >= bytes.Length)
                    {
                        code = 0;
                        return false;
                    }
                    int length = bytes[offset++];
                    if (length == 0)
                    {
                        code = 0;
                        return false;
                    }
                    if (offset + length > bytes.Length)
                    {
                        code = 0;
                        return false;
                    }
                    remainingInSubBlock = length;
                }
                accumulator |= bytes[offset++] << bitsInAccumulator;
                bitsInAccumulator += 8;
                remainingInSubBlock--;
            }
            code = accumulator & ((1 << codeSize) - 1);
            accumulator >>= codeSize;
            bitsInAccumulator -= codeSize;
            return true;
        }
    }
}
