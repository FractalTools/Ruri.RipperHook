using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using System.Text.RegularExpressions;

namespace Ruri.RipperHook.CLI;

/// <summary>
/// Puts one finished export into a mod root. The export is deterministic, so the mod root holds no copy of it
/// that anything else has to keep: every class folder of the export is mapped to the one folder of the mod that
/// belongs to the exporter alone, and that folder is made to equal what the export holds -- files the export no
/// longer has are deleted, files that are the same are left untouched, the rest are moved in from the staging
/// folder (which is on the mod root's volume, so a move is a rename and a large export costs no copy).
/// </summary>
internal static class ModRootSync
{
    private const string ArtsFolder = "Assets/Arts";
    private const string DataFolder = "Assets/Data/Gameplay";
    private const string MetaSuffix = ".meta";
    private const string AsideFolder = "RipperHookModRoot";

    /// <summary>Class folders of the export that hold art whatever their files are named; every other top folder (a data class, or the first segment of a container path the assets are addressed by) goes to the data folder unless the file itself is art.</summary>
    private static readonly HashSet<string> ArtClasses = new(StringComparer.Ordinal) { "Mesh", "Texture2D", "AudioClip" };

    /// <summary>A file outside the art class folders with one of these extensions is art all the same (a texture, a mesh or a sound the project kept in that folder) and goes to the art folder of its class.</summary>
    private static readonly HashSet<string> ArtExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ktx2", ".png", ".tga", ".mesh", ".ogg" };

    /// <summary>Paths of the mod, relative to its root, inside the exporter's folders that are not export products (the mod's content library) and so are never deleted.</summary>
    private static readonly string[] Preserved = ["Assets/Data/Gameplay/Resources/ModContent/"];

    private static readonly Regex GuidToken = new("(?<![0-9a-f])[0-9a-f]{32}(?![0-9a-f])", RegexOptions.CultureInvariant);

    /// <summary>The guids each authored file of the mod names, joined by ';' within a file and by '|' between files, so the export reaches them and pairs what one file names together.</summary>
    public static string AuthoredReferences(string modRoot, bool written)
    {
        string root = Path.GetFullPath(modRoot);
        string assets = Path.Combine(root, "Assets");
        List<string> files = [];
        foreach (string file in Directory.Exists(assets) ? Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories) : [])
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (written && Owned(relative))
            {
                continue;
            }
            string[] guids = [.. GuidToken.Matches(File.ReadAllText(file)).Select(match => match.Value).Distinct(StringComparer.Ordinal)];
            if (guids.Length > 0)
            {
                files.Add(string.Join(';', guids));
            }
        }
        return string.Join('|', files);
    }

    private static bool Owned(string relative) => (relative.StartsWith(ArtsFolder + "/", StringComparison.OrdinalIgnoreCase) || relative.StartsWith(DataFolder + "/", StringComparison.OrdinalIgnoreCase))
        && !Preserved.Any(prefix => relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The staging folder of one export: next to nothing else, on the volume of the mod root.</summary>
    public static string StagingFor(string modRoot)
    {
        string full = Path.GetFullPath(modRoot);
        return Path.Combine(Path.GetPathRoot(full)!, "ModRootStaging", Guid.NewGuid().ToString("N"));
    }

    public static void DeleteStaging(string staging)
    {
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, true);
        }
        string? parent = Path.GetDirectoryName(staging);
        if (parent is not null && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
        {
            Directory.Delete(parent);
        }
    }

    public static string Run(string staging, string modRoot)
    {
        string assets = Path.Combine(staging, "Assets");
        if (!Directory.Exists(assets))
        {
            throw new InvalidDataException($"The export holds no Assets folder: {assets}");
        }
        string root = Path.GetFullPath(modRoot);
        Dictionary<string, string> plan = new(StringComparer.OrdinalIgnoreCase);
        foreach (string classFolder in Directory.GetDirectories(assets))
        {
            string name = Path.GetFileName(classFolder);
            foreach (string file in Directory.EnumerateFiles(classFolder, "*", SearchOption.AllDirectories))
            {
                string inside = Path.GetRelativePath(classFolder, file).Replace('\\', '/');
                string folder = ArtClasses.Contains(name) || IsArt(inside) ? ArtsFolder : DataFolder;
                plan[Relative(folder, name) + "/" + inside] = file;
            }
        }

        int deleted = 0;
        foreach (string target in (string[])[ArtsFolder, DataFolder])
        {
            string directory = Path.Combine(root, target.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(directory))
            {
                continue;
            }
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).ToList())
            {
                if (Owned(Path.GetRelativePath(root, file).Replace('\\', '/')))
                {
                    File.Delete(file);
                    deleted++;
                }
            }
            RemoveEmpty(directory);
        }

        foreach ((string relative, string source) in plan)
        {
            string destination = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(source, destination, true);
        }
        string aside = Path.Combine(Path.GetTempPath(), AsideFolder);
        Directory.CreateDirectory(aside);
        foreach (string file in Directory.GetFiles(staging))
        {
            File.Move(file, Path.Combine(aside, Path.GetFileName(file)), true);
        }
        return $"[ModRoot] {root}: {deleted} files cleared, {plan.Count} written; files of the export outside Assets (reports) are in {aside}";
    }

    private static string Relative(string folder, string name) => folder + "/" + name;

    private static bool IsArt(string inside)
    {
        string name = inside.EndsWith(MetaSuffix, StringComparison.Ordinal) ? inside[..^MetaSuffix.Length] : inside;
        return ArtExtensions.Contains(Path.GetExtension(name));
    }

    private static void RemoveEmpty(string directory)
    {
        foreach (string child in Directory.GetDirectories(directory))
        {
            RemoveEmpty(child);
        }
        if (!Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }
}
