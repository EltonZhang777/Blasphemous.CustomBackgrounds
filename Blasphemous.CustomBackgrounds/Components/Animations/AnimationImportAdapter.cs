using Blasphemous.CustomBackgrounds.Extensions;
using Blasphemous.ModdingAPI.Files;
using System;
using System.IO;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Thin production adapter between FileHandler/Unity image APIs and the pure import policy.
/// All classification, setting validation, and cell ordering live in <see cref="AnimationImportPolicy"/>.
/// </summary>
internal static class AnimationImportAdapter
{
    internal static AnimationImportPlan Import(
        FileHandler fileHandler,
        string fileName,
        AnimationImportInfo importInfo,
        string backgroundName,
        out AnimationInfo animationInfo)
    {
        animationInfo = null;
        byte[] sourceBytes = ReadSourceBytes(fileHandler, fileName, backgroundName);
        if (sourceBytes == null)
        {
            // The policy owns the contextual missing-asset diagnostic.
            return AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(backgroundName, fileName, null, importInfo?.ImportSettings, null, null));
        }

        AnimationContentKind contentKind = AnimationImportPolicy.Classify(sourceBytes, fileName);
        if (contentKind != AnimationContentKind.NonGifRaster)
        {
            AnimationImportPlan gifPlan = AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(backgroundName, fileName, sourceBytes, importInfo?.ImportSettings, null, null));

            // A misplaced setting or invalid signature has already been rejected by the policy.
            // A valid GIF signature never falls back to fixed-grid loading or a placeholder.
            throw new AnimationImportException(
                AnimationImportFailureKind.GifDecodingUnavailable,
                backgroundName,
                fileName,
                null,
                $"{AnimationImportPolicy.DescribeContext(backgroundName, fileName)}: GIF error: {DescribeSignature(gifPlan.ContentKind)} content was classified for the GIF path, but GIF decoding is not enabled in this build yet; nothing was registered and no raster fallback was attempted.");
        }

        if (importInfo != null && importInfo.ImportSettings.UnreadableReason != null)
        {
            // A settings subtree that even the bounded recovery could not read must be reported
            // before touching Unity's raster decoder. Valid JSON never reaches this branch.
            AnimationImportPolicy.ValidateSettings(
                importInfo.ImportSettings, backgroundName, fileName, null, null, out _, out _);
        }

        Texture2D texture = null;
        int decodedWidth = 0;
        int decodedHeight = 0;
        Exception decodeException = null;
        try
        {
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (ImageConversion.LoadImage(texture, sourceBytes, false))
            {
                decodedWidth = texture.width;
                decodedHeight = texture.height;
            }
            else
            {
                DestroyUnityObject(texture);
                texture = null;
            }
        }
        catch (Exception exception)
        {
            decodeException = exception;
            DestroyUnityObject(texture);
            texture = null;
        }

        if (texture == null)
        {
            if (decodeException != null)
            {
                throw new AnimationImportException(
                    AnimationImportFailureKind.ImageDecodeFailed,
                    backgroundName,
                    fileName,
                    null,
                    $"{AnimationImportPolicy.DescribeContext(backgroundName, fileName)}: image error: decoding the non-GIF raster failed with {decodeException.GetType().Name}: {decodeException.Message}",
                    decodeException);
            }

            // LoadImage returned false: let the policy produce the canonical image diagnostic.
            return AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(backgroundName, fileName, sourceBytes, importInfo?.ImportSettings, null, null));
        }

        try
        {
            AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(
                    backgroundName,
                    fileName,
                    sourceBytes,
                    importInfo?.ImportSettings,
                    decodedWidth,
                    decodedHeight));
            animationInfo = CreateFixedGridAnimation(texture, plan, backgroundName, fileName);
            return plan;
        }
        catch
        {
            DestroyUnityObject(texture);
            throw;
        }
    }

    private static byte[] ReadSourceBytes(FileHandler fileHandler, string fileName, string backgroundName)
    {
        if (fileHandler == null || string.IsNullOrEmpty(fileName))
            return null;

        try
        {
            string sourcePath = Path.Combine(fileHandler.GetDataPath(), fileName);
            return File.Exists(sourcePath) ? File.ReadAllBytes(sourcePath) : null;
        }
        catch (Exception exception)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.MissingAsset,
                backgroundName,
                fileName,
                null,
                $"{AnimationImportPolicy.DescribeContext(backgroundName, fileName)}: asset error: the source file is missing or could not be read ({exception.Message}).",
                exception);
        }
    }

    private static AnimationInfo CreateFixedGridAnimation(
        Texture2D texture,
        AnimationImportPlan plan,
        string backgroundName,
        string fileName)
    {
        Sprite[] sprites = new Sprite[plan.Cells.Count];
        try
        {
            // Preserve the legacy animated-background options exactly while replacing only the
            // unsafe loader: pivot (0.5, 0), default 32 PPU, point filtering, tight sprites.
            var options = new SpriteImportOptions
            {
                Pivot = new Vector2(0.5f, 0f)
            };
            if (options.UsePointFilter)
                texture.filterMode = FilterMode.Point;

            for (int index = 0; index < plan.Cells.Count; index++)
            {
                AnimationCell cell = plan.Cells[index];
                sprites[index] = Sprite.Create(
                    texture,
                    new Rect(cell.X, cell.Y, cell.Width, cell.Height),
                    options.Pivot,
                    options.PixelsPerUnit,
                    0u,
                    options.MeshType,
                    options.Border);
                if (sprites[index] == null)
                {
                    throw new InvalidOperationException(
                        $"Sprite.Create returned null for frame {index} (cell {cell.Width}x{cell.Height} at {cell.X},{cell.Y}).");
                }
            }

            if (!plan.SecondsPerFrame.HasValue || !plan.FrameCount.HasValue)
                throw new InvalidOperationException("The fixed-grid import plan is incomplete.");

            return new AnimationInfo(sprites, plan.SecondsPerFrame.Value);
        }
        catch (Exception exception)
        {
            for (int index = 0; index < sprites.Length; index++)
                DestroyUnityObject(sprites[index]);

            if (exception is AnimationImportException)
                throw;

            throw new AnimationImportException(
                AnimationImportFailureKind.ImageDecodeFailed,
                backgroundName,
                fileName,
                null,
                $"{AnimationImportPolicy.DescribeContext(backgroundName, fileName)}: image error: failed to prepare decoded raster {plan.DecodedWidth}x{plan.DecodedHeight} as {plan.FrameCount} fixed-grid frames of {plan.FrameWidth}x{plan.FrameHeight}: {exception.Message}",
                exception);
        }
    }

    private static string DescribeSignature(AnimationContentKind contentKind)
    {
        return contentKind == AnimationContentKind.Gif87a ? "GIF87a" : "GIF89a";
    }

    private static void DestroyUnityObject(UnityEngine.Object unityObject)
    {
        if (unityObject == null)
            return;

        try
        {
            UnityEngine.Object.Destroy(unityObject);
        }
        catch (Exception)
        {
            // Cleanup must not replace the concrete import failure being reported.
        }
    }
}
