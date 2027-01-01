using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Converts author JSON into the untyped declaration consumed by the pure validator. This type makes no
/// acceptance or fallback decisions.
/// </summary>
internal static class StartupLogoDeclarationReader
{
    internal static bool TryRead(string json, out StartupLogoDeclaration declaration, out string failureReason)
    {
        declaration = null;
        failureReason = null;
        if (string.IsNullOrEmpty(json))
        {
            failureReason = "the metadata file was empty";
            return false;
        }

        JObject root;
        try
        {
            JToken token = JToken.Parse(json);
            root = token as JObject;
            if (root == null)
            {
                failureReason = "the metadata root must be a JSON object";
                return false;
            }
        }
        catch (Exception exception)
        {
            failureReason = "the metadata was not valid JSON (" + exception.Message + ")";
            return false;
        }

        List<string> propertyNames = new();
        foreach (JProperty property in root.Properties())
        {
            propertyNames.Add(property.Name);
        }

        declaration = new StartupLogoDeclaration
        {
            Name = ReadString(root, "name"),
            FileName = ReadString(root, "fileName"),
            SpriteType = ReadString(root, "spriteType"),
            FitType = ReadString(root, "fitType"),
            SpriteImportInfo = ReadSpriteImport(root),
            AnimationImportInfo = ReadAnimationImport(root),
            DeclaredPropertyNames = propertyNames.ToArray(),
        };
        return true;
    }

    private static string ReadString(JObject owner, string name)
    {
        JProperty property = Find(owner, name);
        if (property == null || property.Value.Type != JTokenType.String)
        {
            return null;
        }

        return property.Value.Value<string>();
    }

    private static StartupLogoSpriteImportDeclaration ReadSpriteImport(JObject root)
    {
        JProperty property = Find(root, "spriteImportInfo");
        if (property == null)
        {
            return null;
        }

        JObject source = property.Value as JObject;
        if (source == null)
        {
            return new StartupLogoSpriteImportDeclaration { IsPresent = true, HasInvalidValues = true };
        }

        StartupLogoSpriteImportDeclaration declaration = new() { IsPresent = true };
        double number;
        number = declaration.PixelsPerUnit;
        if (!TryReadOptionalNumber(source, "PixelsPerUnit", ref number, out bool malformed))
        {
            declaration.HasInvalidValues = true;
        }
        declaration.PixelsPerUnit = number;

        JProperty pivotProperty = Find(source, "Pivot");
        if (pivotProperty != null)
        {
            JObject pivot = pivotProperty.Value as JObject;
            if (pivot == null)
            {
                declaration.HasInvalidValues = true;
            }
            else
            {
                number = declaration.PivotX;
                TryReadOptionalNumber(pivot, "X", ref number, out malformed);
                declaration.HasInvalidValues |= malformed;
                declaration.PivotX = number;
                number = declaration.PivotY;
                TryReadOptionalNumber(pivot, "Y", ref number, out malformed);
                declaration.HasInvalidValues |= malformed;
                declaration.PivotY = number;
                number = declaration.PivotZ;
                TryReadOptionalNumber(pivot, "Z", ref number, out malformed);
                declaration.HasInvalidValues |= malformed;
                declaration.PivotZ = number;
            }
        }

        return declaration;
    }

    private static StartupLogoAnimationImportDeclaration ReadAnimationImport(JObject root)
    {
        JProperty property = Find(root, "animationImportInfo");
        if (property == null)
        {
            return null;
        }

        JObject source = property.Value as JObject;
        if (source == null)
        {
            return new StartupLogoAnimationImportDeclaration { IsPresent = true, HasInvalidValues = true };
        }

        StartupLogoAnimationImportDeclaration declaration = new() { IsPresent = true };
        double number = declaration.Width;
        TryReadOptionalNumber(source, "Width", ref number, out bool malformed);
        declaration.HasInvalidValues |= malformed;
        declaration.Width = number;
        number = declaration.Height;
        TryReadOptionalNumber(source, "Height", ref number, out malformed);
        declaration.HasInvalidValues |= malformed;
        declaration.Height = number;
        number = declaration.SecondsPerFrame;
        TryReadOptionalNumber(source, "SecondsPerFrame", ref number, out malformed);
        declaration.HasInvalidValues |= malformed;
        declaration.SecondsPerFrame = number;
        return declaration;
    }

    private static bool TryReadOptionalNumber(
        JObject owner,
        string name,
        ref double target,
        out bool malformed)
    {
        malformed = false;
        JProperty property = Find(owner, name);
        if (property == null)
        {
            return true;
        }

        JToken token = property.Value;
        if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
        {
            malformed = true;
            return false;
        }

        try
        {
            target = token.Value<double>();
            return true;
        }
        catch (Exception)
        {
            malformed = true;
            return false;
        }
    }

    private static JProperty Find(JObject owner, string name)
    {
        foreach (JProperty property in owner.Properties())
        {
            if (string.Equals(property.Name, name, StringComparison.Ordinal))
            {
                return property;
            }
        }

        return null;
    }
}
