using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

using System.Text.RegularExpressions;

namespace Ruri.RipperHook.CLI;

/// <summary>
/// Puts one finished export into a mod root. Every class folder of the export is mapped to a folder of the mod and its
/// files are moved in from the staging folder (on the mod root's volume, so a move is a rename). Each import request owns
/// only the files its export wrote: the mod root keeps one list per request, and a file on the request's last list that
/// this export no longer writes is deleted, as MSBuild's IncrementalClean deletes the prior writes of a project's own
/// FileListAbsolute.txt that the current build did not write (Microsoft.Common.CurrentVersion.targets:388, :5795-5837);
/// a file another request's list names is still that request's and stays.
/// </summary>
internal static class ModRootSync
{
    private const string ArtsFolder = "Assets/Arts";
    private const string DataFolder = "Assets/Data/Gameplay";
    private const string MetaSuffix = ".meta";
    private const string AsideFolder = "RipperHookModRoot";
    private const string FileListFolder = "ExportFileList";
    private const string FileListExtension = ".txt";

    /// <summary>Class folders of the export that hold art whatever their files are named; every other top folder (a data class, or the first segment of a container path the assets are addressed by) goes to the data folder unless the file itself is art.</summary>
    private static readonly HashSet<string> ArtClasses = new(StringComparer.Ordinal) { "Mesh", "Texture2D", "AudioClip" };

    /// <summary>A file outside the art class folders with one of these extensions is art all the same (a texture, a mesh or a sound the project kept in that folder) and goes to the art folder of its class.</summary>
    private static readonly HashSet<string> ArtExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ktx2", ".png", ".tga", ".mesh", ".ogg" };

    private static readonly Regex GuidToken = new("(?<![0-9a-f])[0-9a-f]{32}(?![0-9a-f])", RegexOptions.CultureInvariant);

    /// <summary>The guids the authored files of the mod name, joined by ';', so the export reaches them.</summary>
    public static string AuthoredReferences(string modRoot, bool written)
    {
        string root = Path.GetFullPath(modRoot);
        string assets = Path.Combine(root, "Assets");
        HashSet<string> exported = written ? Written(root, static _ => true) : [];
        HashSet<string> guids = new(StringComparer.Ordinal);
        foreach (string file in Directory.Exists(assets) ? Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories) : [])
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (exported.Contains(relative))
            {
                continue;
            }
            string text = File.ReadAllText(file);
            string? own = file.EndsWith(MetaSuffix, StringComparison.Ordinal) ? JsonNode.Parse(text)?["guid"]?.GetValue<string>() : null;
            guids.UnionWith(GuidToken.Matches(text).Select(match => match.Value).Where(guid => guid != own));
        }
        return string.Join(';', guids);
    }

    /// <summary>The files the last exports of the owners the filter keeps wrote into the mod root, relative to the root.</summary>
    private static HashSet<string> Written(string root, Func<string, bool> owners)
    {
        string folder = Path.Combine(root, FileListFolder);
        IEnumerable<string> lists = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*" + FileListExtension).Where(list => owners(Path.GetFileNameWithoutExtension(list))) : [];
        return new HashSet<string>(lists.SelectMany(File.ReadAllLines).Where(static line => line.Length > 0), StringComparer.OrdinalIgnoreCase);
    }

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

    public static string Run(string staging, string modRoot, string owner)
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

        foreach ((string relative, string source) in plan)
        {
            string destination = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(source, destination, true);
        }

        int deleted = 0;
        HashSet<string> others = Written(root, other => !other.Equals(owner, StringComparison.OrdinalIgnoreCase));
        foreach (string orphan in Written(root, other => other.Equals(owner, StringComparison.OrdinalIgnoreCase)).Where(relative => !plan.ContainsKey(relative) && !others.Contains(relative)))
        {
            string file = Path.Combine(root, orphan.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(file))
            {
                File.Delete(file);
                deleted++;
            }
        }
        foreach (string target in (string[])[ArtsFolder, DataFolder])
        {
            string directory = Path.Combine(root, target.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(directory))
            {
                RemoveEmpty(directory);
            }
        }
        Directory.CreateDirectory(Path.Combine(root, FileListFolder));
        File.WriteAllLines(Path.Combine(root, FileListFolder, owner + FileListExtension), plan.Keys.Order(StringComparer.OrdinalIgnoreCase));
        string aside = Path.Combine(Path.GetTempPath(), AsideFolder);
        Directory.CreateDirectory(aside);
        foreach (string file in Directory.GetFiles(staging))
        {
            File.Move(file, Path.Combine(aside, Path.GetFileName(file)), true);
        }
        return $"[ModRoot] {root}: {plan.Count} written, {deleted} files of {owner}'s last export no longer written deleted; files of the export outside Assets (reports) are in {aside}";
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
