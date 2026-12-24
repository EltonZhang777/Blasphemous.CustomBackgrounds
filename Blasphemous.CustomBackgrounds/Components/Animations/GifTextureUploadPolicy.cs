using Blasphemous.CustomBackgrounds.Gif;
using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Pure presentation-side buffer preparation. The decoder exposes top-down RGBA32 rows;
/// Unity Texture2D raw uploads use bottom-up rows. This owns a separate caller copy so no
/// decoder result, frame store or palette-index/scratch buffer is handed to Unity or retained.
/// </summary>
internal static class GifTextureUploadPolicy
{
    internal static byte[] CreateUnityUploadBuffer(GifFrame frame)
    {
        if (frame == null)
            throw new ArgumentNullException(nameof(frame));

        long expected = (long)frame.CanvasWidth * frame.CanvasHeight * 4L;
        byte[] upload = frame.CopyRgbaPixels();
        if (frame.CanvasWidth <= 0 || frame.CanvasHeight <= 0 || expected != upload.Length)
            throw new InvalidOperationException("The decoded RGBA canvas dimensions do not match its pixel byte count.");

        int stride = frame.CanvasWidth * 4;
        byte[] scratch = null;
        try
        {
            // Swap complete rows in place. Only one caller-owned upload copy is allocated;
            // the original decoder frame remains top-down and unchanged.
            scratch = new byte[stride];
            for (int topRow = 0, bottomRow = frame.CanvasHeight - 1; topRow < bottomRow; topRow++, bottomRow--)
            {
                int topOffset = topRow * stride;
                int bottomOffset = bottomRow * stride;
                Buffer.BlockCopy(upload, topOffset, scratch, 0, stride);
                Buffer.BlockCopy(upload, bottomOffset, upload, topOffset, stride);
                Buffer.BlockCopy(scratch, 0, upload, bottomOffset, stride);
            }
        }
        finally
        {
            if (scratch != null)
                Array.Clear(scratch, 0, scratch.Length);
        }
        return upload;
    }
}
