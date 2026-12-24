using Blasphemous.CustomBackgrounds.Extensions;
using Blasphemous.CustomBackgrounds.Gif;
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
            // A valid GIF signature enters the managed decoder directly: never LoadImage,
            // fixed-grid loading, a placeholder, or an extension-based alternate path.
            return ImportGif(sourceBytes, gifPlan, backgroundName, fileName, out animationInfo);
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
            SpriteImportOptions options = CreateAnimatedSpriteOptions();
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

    private static AnimationImportPlan ImportGif(
        byte[] sourceBytes,
        AnimationImportPlan signaturePlan,
        string backgroundName,
        string fileName,
        out AnimationInfo animationInfo)
    {
        animationInfo = null;
        AnimationImportPlan plan;
        GifDecodeResult decoded = DecodeGifForImport(sourceBytes, signaturePlan, backgroundName, fileName, out plan);
        animationInfo = CreateGifAnimation(decoded, plan, backgroundName, fileName);
        return plan;
    }

    /// <summary>
    /// The complete managed half of GIF import, with no Unity calls and no registration:
    /// apply the explicit decoder budgets, return structured failure through the shared
    /// contextual import exception, and size the plan from the decoded logical canvas.
    /// Internal so the actual adapter path can be exercised by deterministic net48 tests.
    /// </summary>
    internal static GifDecodeResult DecodeGifForImport(
        byte[] sourceBytes,
        AnimationImportPlan signaturePlan,
        string backgroundName,
        string fileName,
        out AnimationImportPlan plan)
    {
        // Single replaceable configuration seam. These ceilings are explicitly unapproved
        // development/measurement bounds, not approved release production limits (#51/#52 own those).
        return DecodeGifForImport(
            sourceBytes,
            signaturePlan,
            backgroundName,
            fileName,
            GifImportCeilings.CreateDevelopmentLimits(),
            out plan);
    }

    /// <summary>
    /// Same complete managed import path with caller-explicit controlled decoder ceilings.
    /// Deterministic tests and later #51/#52 measurement can vary only the limits while keeping
    /// this decoder, composition, timing policy and plan path identical to production.
    /// </summary>
    internal static GifDecodeResult DecodeGifForImport(
        byte[] sourceBytes,
        AnimationImportPlan signaturePlan,
        string backgroundName,
        string fileName,
        GifDecodeLimits limits,
        out AnimationImportPlan plan)
    {
        plan = null;
        if (signaturePlan == null)
            throw new ArgumentNullException(nameof(signaturePlan));
        if (sourceBytes == null)
            throw new ArgumentNullException(nameof(sourceBytes));
        if (limits == null)
            throw new ArgumentNullException(nameof(limits));
        string context = AnimationImportPolicy.DescribeContext(backgroundName, fileName);

        GifDecodeResult decoded = GifDecoder.Decode(sourceBytes, limits);
        if (!decoded.IsSuccess)
            throw GifImportDiagnostics.ToImportException(decoded.Error, backgroundName, fileName);

        try
        {
            plan = GifAnimationImportPolicy.CreateGifPlan(signaturePlan, decoded);
        }
        catch (Exception exception)
        {
            plan = null;
            throw new AnimationImportException(
                AnimationImportFailureKind.ImageDecodeFailed,
                backgroundName,
                fileName,
                null,
                $"{context}: GIF presentation error: the managed decoder succeeded but its composed frames could not be mapped onto the animation plan ({exception.GetType().Name}: {exception.Message}); nothing was registered.",
                exception);
        }

        return decoded;
    }

    /// <summary>
    /// Thin Unity ownership shell. Pure sizing, delay mapping, upload orientation and rollback
    /// bookkeeping live in separately testable policy/lease types. The decoder result and its
    /// index/LZW/scratch storage never leave ImportGif; each frame's single upload copy is cleared
    /// as soon as Unity has copied it into native texture storage and is never retained on the animation.
    /// All validation, ordering, cleanup and rollback bookkeeping live in the managed assembler;
    /// native texture/sprite calls are real Unity calls and are not exercised by xUnit.
    /// </summary>
    private static AnimationInfo CreateGifAnimation(
        GifDecodeResult decoded,
        AnimationImportPlan plan,
        string backgroundName,
        string fileName)
    {
        string context = AnimationImportPolicy.DescribeContext(backgroundName, fileName);
        try
        {
            var unityFactory = new UnityGifPresentationFactory(CreateAnimatedSpriteOptions());
            return GifAnimationAssembler.Build<Texture2D, Sprite, AnimationInfo>(
                decoded,
                plan,
                unityFactory,
                (sprites, schedule, repetition) => new AnimationInfo(sprites, schedule, repetition));
        }
        catch (Exception exception)
        {
            if (exception is AnimationImportException)
                throw;

            int widthText = plan?.FrameWidth ?? decoded?.CanvasWidth ?? 0;
            int heightText = plan?.FrameHeight ?? decoded?.CanvasHeight ?? 0;
            int frameCountText = plan?.FrameCount ?? decoded?.Frames.Count ?? 0;
            throw new AnimationImportException(
                AnimationImportFailureKind.ImageDecodeFailed,
                backgroundName,
                fileName,
                null,
                $"{context}: GIF presentation error: failed to materialize the decoded {widthText}x{heightText} logical canvas as {frameCountText} full-canvas animation sprite(s) ({exception.GetType().Name}: {exception.Message}); every tentative Unity texture/sprite was destroyed and nothing was registered.",
                exception);
        }
    }

    /// <summary>
    /// Thin UnityEngine implementation of the managed assembly operations. Existing animated
    /// background sprite options (pivot 0.5,0; 32 PPU; tight mesh; point filtering) are shared
    /// with fixed-grid sprites. Native calls remain outside the xUnit evidence boundary.
    /// </summary>
    private sealed class UnityGifPresentationFactory : IGifPresentationResourceFactory<Texture2D, Sprite>
    {
        private readonly SpriteImportOptions options;

        internal UnityGifPresentationFactory(SpriteImportOptions options)
        {
            this.options = options;
        }

        public Texture2D CreateTexture(int width, int height)
        {
            return new Texture2D(width, height, TextureFormat.RGBA32, false);
        }

        public void SetPointFilter(Texture2D texture)
        {
            if (options.UsePointFilter)
                texture.filterMode = FilterMode.Point;
        }

        public void LoadRawTextureData(Texture2D texture, byte[] bottomUpRgba)
        {
            texture.LoadRawTextureData(bottomUpRgba);
        }

        public void ApplyTexture(Texture2D texture)
        {
            texture.Apply(false, true);
        }

        public Sprite CreateSprite(Texture2D texture, int width, int height)
        {
            return Sprite.Create(
                texture,
                new Rect(0f, 0f, width, height),
                options.Pivot,
                options.PixelsPerUnit,
                0u,
                options.MeshType,
                options.Border);
        }

        public void DestroyTexture(Texture2D texture)
        {
            DestroyUnityObject(texture);
        }

        public void DestroySprite(Sprite sprite)
        {
            DestroyUnityObject(sprite);
        }
    }

    private static SpriteImportOptions CreateAnimatedSpriteOptions()
    {
        // The mod's established animated-background defaults: pivot (0.5, 0), 32 PPU,
        // point filtering and tight meshes. Both fixed-grid and full-canvas GIF sprites use this.
        return new SpriteImportOptions
        {
            Pivot = new Vector2(0.5f, 0f)
        };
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
