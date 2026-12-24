using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

/// <summary>
/// Test-only resource factory and driver for the SAME managed import, policy and assembly
/// code used by the Unity shell. No native Texture2D/Sprite API is called: textures are
/// ordinary fake records and sprites are existing non-native FormatterServices placeholders.
/// </summary>
internal sealed class FakeGifResourceFactory : IGifPresentationResourceFactory<FakeGifTexture, Sprite>
{
    private readonly Sprite[] sprites;
    private readonly List<Sprite> returnedSprites = new List<Sprite>();

    internal FakeGifResourceFactory(Sprite[] sprites)
    {
        this.sprites = sprites ?? throw new ArgumentNullException(nameof(sprites));
    }

    internal List<string> Events { get; } = new List<string>();
    internal List<FakeGifTexture> Textures { get; } = new List<FakeGifTexture>();
    internal List<byte[]> UploadReferences { get; } = new List<byte[]>();
    internal List<byte[]> UploadCopies { get; } = new List<byte[]>();
    internal List<Sprite> ReturnedSprites => returnedSprites;
    internal int LoadCalls { get; private set; }
    internal int SpriteCalls { get; private set; }
    internal int ThrowOnTextureIndex { get; set; } = -1;
    internal int ThrowOnLoadIndex { get; set; } = -1;
    internal int ThrowOnApplyIndex { get; set; } = -1;
    internal int ThrowOnSpriteIndex { get; set; } = -1;
    internal int ReturnNullSpriteAtIndex { get; set; } = -1;

    public FakeGifTexture CreateTexture(int width, int height)
    {
        int index = Textures.Count;
        Events.Add("CreateTexture:" + index + ":" + width + "x" + height);
        if (ThrowOnTextureIndex == index)
            throw new FakePresentationFailure("injected texture creation failure " + index);
        var texture = new FakeGifTexture(index, width, height);
        Textures.Add(texture);
        return texture;
    }

    public void SetPointFilter(FakeGifTexture texture)
    {
        Events.Add("SetPoint:" + texture.Id);
        texture.PointFilter = true;
    }

    public void LoadRawTextureData(FakeGifTexture texture, byte[] bottomUpRgba)
    {
        int index = LoadCalls++;
        Events.Add("Load:" + texture.Id);
        UploadReferences.Add(bottomUpRgba);
        UploadCopies.Add((byte[])bottomUpRgba.Clone());
        texture.LoadedBytes = UploadCopies[UploadCopies.Count - 1];
        if (ThrowOnLoadIndex == index)
            throw new FakePresentationFailure("injected upload failure " + index);
    }

    public void ApplyTexture(FakeGifTexture texture)
    {
        Events.Add("Apply:" + texture.Id);
        texture.Applied = true;
        if (ThrowOnApplyIndex == texture.Id)
            throw new FakePresentationFailure("injected apply failure " + texture.Id);
    }

    public Sprite CreateSprite(FakeGifTexture texture, int width, int height)
    {
        int index = SpriteCalls++;
        Events.Add("CreateSprite:" + index + ":" + width + "x" + height + ":texture" + texture.Id);
        if (ThrowOnSpriteIndex == index)
            throw new FakePresentationFailure("injected sprite creation failure " + index);
        if (ReturnNullSpriteAtIndex == index)
            return null!;
        Sprite sprite = sprites[index];
        texture.Sprite = sprite;
        returnedSprites.Add(sprite);
        return sprite;
    }

    public void DestroyTexture(FakeGifTexture texture)
    {
        Events.Add("DestroyTexture:" + texture.Id);
        texture.Destroyed = true;
    }

    public void DestroySprite(Sprite sprite)
    {
        int index = -1;
        for (int candidate = 0; candidate < sprites.Length; candidate++)
        {
            if (ReferenceEquals(sprites[candidate], sprite))
            {
                index = candidate;
                break;
            }
        }
        Events.Add("DestroySprite:" + index);
    }
}

internal sealed class FakeGifTexture
{
    internal FakeGifTexture(int id, int width, int height)
    {
        Id = id;
        Width = width;
        Height = height;
    }

    internal int Id { get; }
    internal int Width { get; }
    internal int Height { get; }
    internal bool PointFilter { get; set; }
    internal bool Applied { get; set; }
    internal bool Destroyed { get; set; }
    internal byte[] LoadedBytes { get; set; } = Array.Empty<byte>();
    internal Sprite Sprite { get; set; } = null!;
}

internal sealed class FakePresentationFailure : Exception
{
    internal FakePresentationFailure(string message) : base(message) { }
}

internal static class GifManagedPresentationHarness
{
    internal const string BackgroundName = "Crimson Vue";
    internal const string FileName = "crimson.gif";

    internal static AnimationImportPlan SignaturePlan(byte[] bytes)
    {
        return AnimationImportPolicy.Evaluate(
            new AnimationImportRequest(BackgroundName, FileName, bytes, null, null, null));
    }

    internal static GifDecodeResult DecodeThroughImport(byte[] gif, out AnimationImportPlan plan)
    {
        return AnimationImportAdapter.DecodeGifForImport(
            gif, SignaturePlan(gif), BackgroundName, FileName, out plan);
    }

    internal static Sprite[] CreateSprites(int count)
    {
        Sprite[] sprites = new Sprite[count];
        for (int i = 0; i < count; i++)
            sprites[i] = (Sprite)FormatterServices.GetUninitializedObject(typeof(Sprite));
        return sprites;
    }

    internal static AnimationInfo BuildAnimationForTest(
        byte[] gif,
        out GifDecodeResult decoded,
        out AnimationImportPlan plan,
        FakeGifResourceFactory? factory = null)
    {
        decoded = DecodeThroughImport(gif, out plan);
        if (factory == null)
            factory = new FakeGifResourceFactory(CreateSprites(decoded.Frames.Count));
        return GifAnimationAssembler.Build<FakeGifTexture, Sprite, AnimationInfo>(
            decoded,
            plan,
            factory,
            (sprites, schedule, repetition) => new AnimationInfo(sprites, schedule, repetition));
    }
}
