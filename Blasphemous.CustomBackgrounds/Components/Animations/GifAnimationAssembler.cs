using Blasphemous.CustomBackgrounds.Gif;
using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Managed resource operations needed to present full-canvas GIF frames. The production
/// implementation is the thin UnityEngine shell; deterministic tests inject a fake and
/// exercise the exact validation, upload cleanup, ordering and rollback below.
/// </summary>
internal interface IGifPresentationResourceFactory<TTexture, TSprite>
    where TTexture : class
    where TSprite : class
{
    TTexture CreateTexture(int width, int height);
    void SetPointFilter(TTexture texture);
    void LoadRawTextureData(TTexture texture, byte[] bottomUpRgba);
    void ApplyTexture(TTexture texture);
    TSprite CreateSprite(TTexture texture, int width, int height);
    void DestroyTexture(TTexture texture);
    void DestroySprite(TSprite sprite);
}

/// <summary>
/// Pure managed presentation assembly shared by the Unity GIF shell and non-native tests.
/// It validates every composed frame and the complete plan before acquiring any resource,
/// materializes one full logical-canvas texture/sprite per authored frame in display order,
/// clears each transient upload buffer immediately after Unity consumes it, constructs the
/// result only after all frames exist, and owns rollback of every resource on any failure.
/// </summary>
internal static class GifAnimationAssembler
{
    internal static TResult Build<TTexture, TSprite, TResult>(
        GifDecodeResult decoded,
        AnimationImportPlan plan,
        IGifPresentationResourceFactory<TTexture, TSprite> factory,
        Func<TSprite[], FrameSchedule, FrameRepetition, TResult> commit)
        where TTexture : class
        where TSprite : class
    {
        if (decoded == null)
            throw new ArgumentNullException(nameof(decoded));
        if (plan == null)
            throw new ArgumentNullException(nameof(plan));
        if (factory == null)
            throw new ArgumentNullException(nameof(factory));
        if (commit == null)
            throw new ArgumentNullException(nameof(commit));
        if (!decoded.IsSuccess)
            throw new InvalidOperationException("A failed GIF decode cannot be materialized as an animation.");

        int width = decoded.CanvasWidth;
        int height = decoded.CanvasHeight;
        int frameCount = decoded.Frames.Count;
        if (width <= 0 || height <= 0 || frameCount <= 0)
            throw new InvalidOperationException("A successful GIF decode must have a positive logical canvas and at least one frame.");
        long expectedRgbaBytes = (long)width * height * 4L;
        if (expectedRgbaBytes > int.MaxValue)
            throw new InvalidOperationException("The logical GIF canvas RGBA frame is not representable as a managed byte array.");
        if (!plan.IsGif
            || plan.DecodedWidth != width || plan.DecodedHeight != height
            || plan.FrameWidth != width || plan.FrameHeight != height
            || plan.FrameCount != frameCount
            || plan.Columns.HasValue || plan.Rows.HasValue
            || plan.Cells.Count != 0)
        {
            throw new InvalidOperationException("The GIF import plan does not describe every composed frame as one full logical-canvas sprite.");
        }

        // Validate the entire decoded frame set before asking the factory for any native or
        // fake resource. A malformed late frame therefore cannot leave earlier resources behind.
        for (int index = 0; index < frameCount; index++)
        {
            GifFrame frame = decoded.Frames[index];
            if (frame == null || frame.Index != index || frame.CanvasWidth != width || frame.CanvasHeight != height)
                throw new InvalidOperationException("GIF frame " + index + " does not match its authored display index and full logical canvas.");
            byte[] probe = frame.CopyRgbaPixels();
            if (probe == null || probe.LongLength != expectedRgbaBytes)
                throw new InvalidOperationException("GIF frame " + index + " does not contain one complete top-down RGBA logical canvas.");
        }

        // Policy must succeed in full before the first resource is constructed.
        FrameSchedule schedule = GifAnimationImportPolicy.CreateGifSchedule(decoded);
        FrameRepetition repetition = GifAnimationImportPolicy.GetGifRepetition(decoded.Repetition);
        if (schedule.FrameCount != frameCount)
            throw new InvalidOperationException("The GIF timing schedule does not cover every composed frame.");

        var lease = new AnimationConstructionLease<OwnedResource>(resource =>
        {
            if (resource.IsTexture)
                factory.DestroyTexture((TTexture)resource.Value);
            else
                factory.DestroySprite((TSprite)resource.Value);
        });
        TSprite[] sprites = new TSprite[frameCount];
        byte[] upload = null;
        try
        {
            for (int index = 0; index < frameCount; index++)
            {
                GifFrame frame = decoded.Frames[index];
                TTexture texture = factory.CreateTexture(width, height);
                if (texture == null)
                    throw new InvalidOperationException("The presentation factory returned no texture for GIF frame " + index + ".");
                lease.Track(OwnedResource.Texture(texture));
                factory.SetPointFilter(texture);

                upload = GifTextureUploadPolicy.CreateUnityUploadBuffer(frame);
                factory.LoadRawTextureData(texture, upload);
                Array.Clear(upload, 0, upload.Length);
                upload = null;
                factory.ApplyTexture(texture);

                TSprite sprite = factory.CreateSprite(texture, width, height);
                if (sprite == null)
                    throw new InvalidOperationException("The presentation factory returned no sprite for GIF frame " + index + ".");
                lease.Track(OwnedResource.Sprite(sprite));
                sprites[index] = sprite;
            }

            // No animation result exists until every frame's native resource has been built.
            TResult result = commit(sprites, schedule, repetition);
            lease.Commit();
            return result;
        }
        catch
        {
            lease.ReleaseIfUncommitted();
            if (upload != null)
                Array.Clear(upload, 0, upload.Length);
            throw;
        }
    }

    private sealed class OwnedResource
    {
        private OwnedResource(object value, bool isTexture)
        {
            Value = value;
            IsTexture = isTexture;
        }

        internal object Value { get; }
        internal bool IsTexture { get; }

        internal static OwnedResource Texture(object value) => new OwnedResource(value, true);
        internal static OwnedResource Sprite(object value) => new OwnedResource(value, false);
    }
}
