using System;
using System.Collections.Generic;
using System.IO;

namespace Blasphemous.CustomBackgrounds.Music.Core;

// Pure metadata resolution. It never probes the file system.
internal static class MusicDeclarationResolver
{
    public static MusicDeclarationRegistration Resolve(string backgroundId, string modId, string modDataDirectory, MusicDeclarationParseResult parsed)
    {
        MusicDeclarationRegistration registration = new MusicDeclarationRegistration
        {
            BackgroundId = backgroundId,
            ModId = modId,
        };

        if (parsed == null || parsed.State == MusicDeclarationState.Silent)
        {
            registration.State = MusicDeclarationState.Silent;
            return registration;
        }

        if (parsed.State == MusicDeclarationState.Invalid)
        {
            registration.State = MusicDeclarationState.Invalid;
            registration.Error = parsed.Error ?? "music declaration is invalid.";
            return registration;
        }

        registration.RawFileName = parsed.FileName;
        registration.Playback = parsed.Playback;
        registration.SuppressVanillaMusic = parsed.SuppressVanillaMusic;

        string normalized;
        string fullPath;
        MusicFileFormat format;
        string error;
        if (!TryResolveFile(modDataDirectory, parsed.FileName, out normalized, out fullPath, out format, out error))
        {
            registration.State = MusicDeclarationState.Invalid;
            registration.Error = error;
            return registration;
        }

        registration.State = MusicDeclarationState.Valid;
        registration.NormalizedRelativePath = normalized;
        registration.FullPath = fullPath;
        registration.Format = format;
        return registration;
    }

    internal static bool TryResolveFile(string modDataDirectory, string fileName, out string normalizedRelativePath, out string fullPath, out MusicFileFormat format, out string error)
    {
        normalizedRelativePath = null;
        fullPath = null;
        format = MusicFileFormat.Mp3;
        error = null;

        if (string.IsNullOrEmpty(modDataDirectory) || !Path.IsPathRooted(modDataDirectory))
        {
            error = "the registering mod's absolute data directory is unavailable.";
            return false;
        }

        if (string.IsNullOrEmpty(fileName))
        {
            error = "music.fileName is empty.";
            return false;
        }

        string normalized = fileName.Replace('\\', '/');
        if (normalized.IndexOf('\0') >= 0)
        {
            error = "music.fileName contains a NUL character.";
            return false;
        }

        if (normalized.StartsWith("/", StringComparison.Ordinal) || (normalized.Length >= 2 && normalized[1] == ':'))
        {
            error = "music.fileName '" + fileName + "' must be relative to the registering mod's own data directory.";
            return false;
        }

        if (normalized.EndsWith("/", StringComparison.Ordinal))
        {
            error = "music.fileName '" + fileName + "' must name a file, not a directory.";
            return false;
        }

        foreach (char value in normalized)
        {
            if (value < 32 || value == ':' || value == '*' || value == '?' || value == '"' || value == '<' || value == '>' || value == '|')
            {
                error = "music.fileName '" + fileName + "' contains a character that is not valid in a relative asset path.";
                return false;
            }
        }

        List<string> segments = new List<string>();
        foreach (string segment in normalized.Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    error = "music.fileName '" + fileName + "' escapes the registering mod's data directory.";
                    return false;
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            if (segment.EndsWith(".", StringComparison.Ordinal) || segment.EndsWith(" ", StringComparison.Ordinal))
            {
                error = "music.fileName '" + fileName + "' contains a segment with a trailing dot or space.";
                return false;
            }

            segments.Add(segment);
        }

        if (segments.Count == 0)
        {
            error = "music.fileName '" + fileName + "' does not identify a file.";
            return false;
        }

        normalizedRelativePath = string.Join("/", segments.ToArray());
        string extension = Path.GetExtension(normalizedRelativePath);
        if (string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase))
        {
            format = MusicFileFormat.Mp3;
        }
        else if (string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase))
        {
            format = MusicFileFormat.Wav;
        }
        else
        {
            error = "music.fileName '" + fileName + "' has unsupported extension '" + extension + "'; only .mp3 and .wav are accepted.";
            normalizedRelativePath = null;
            return false;
        }

        try
        {
            string root = Path.GetFullPath(modDataDirectory);
            string rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? root
                : root + Path.DirectorySeparatorChar;
            string combined = Path.Combine(root, normalizedRelativePath.Replace('/', Path.DirectorySeparatorChar));
            string full = Path.GetFullPath(combined);
            if (!full.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                error = "music.fileName '" + fileName + "' escapes the registering mod's data directory.";
                normalizedRelativePath = null;
                return false;
            }

            fullPath = full;
            return true;
        }
        catch (Exception ex)
        {
            error = "music.fileName '" + fileName + "' is not a valid relative asset path: " + ex.Message;
            normalizedRelativePath = null;
            return false;
        }
    }
}
