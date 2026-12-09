using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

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

    /// <summary>The folder of the mod each class folder of the export belongs to. A class folder this table does not name refuses the sync, so a new class has to be placed on purpose.</summary>
    private static readonly Dictionary<string, string> Classes = new(StringComparer.Ordinal)
    {
        ["Mesh"] = ArtsFolder,
        ["Texture2D"] = ArtsFolder,
        ["AudioClip"] = ArtsFolder,
        ["AnimationClip"] = DataFolder,
        ["AnimatorController"] = DataFolder,
        ["AudioMixerController"] = DataFolder,
        ["Avatar"] = DataFolder,
        ["GameObject"] = DataFolder,
        ["GraphicsSettings"] = DataFolder,
        ["LibertyProject"] = DataFolder,
        ["Material"] = DataFolder,
        ["MonoBehaviour"] = DataFolder,
        ["Resources"] = DataFolder,
        ["Skeleton"] = DataFolder,
        ["Sprite"] = DataFolder,
    };

    /// <summary>A file of a data class folder with one of these extensions is art all the same (a texture, a mesh or a sound the project kept in that folder) and goes to the art folder of its class.</summary>
    private static readonly HashSet<string> ArtExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ktx2", ".png", ".mesh", ".ogg" };

    /// <summary>Paths of the mod, relative to its root, inside the exporter's folders that are not export products (the mod's content library) and so are never deleted.</summary>
    private static readonly string[] Preserved = ["Assets/Data/Gameplay/Resources/ModContent/"];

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
        List<string> unmapped = Directory.GetDirectories(assets).Select(Path.GetFileName).Where(name => !Classes.ContainsKey(name!)).ToList()!;
        if (unmapped.Count > 0)
        {
            throw new InvalidDataException($"The export has class folders no mod folder is named for: {string.Join(", ", unmapped)}. Add them to ModRootSync.Classes.");
        }

        Dictionary<string, string> plan = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> owned = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string folder) in Classes)
        {
            owned.Add(Relative(folder, name));
            if (folder == DataFolder)
            {
                owned.Add(Relative(ArtsFolder, name));
            }
        }
        foreach (string classFolder in Directory.GetDirectories(assets))
        {
            string name = Path.GetFileName(classFolder);
            foreach (string file in Directory.EnumerateFiles(classFolder, "*", SearchOption.AllDirectories))
            {
                string inside = Path.GetRelativePath(classFolder, file).Replace('\\', '/');
                string folder = Classes[name] == ArtsFolder || IsArt(inside) ? ArtsFolder : DataFolder;
                plan[Relative(folder, name) + "/" + inside] = file;
            }
        }

        int deleted = 0;
        foreach (string target in owned)
        {
            string directory = Path.Combine(root, target.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(directory))
            {
                continue;
            }
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).ToList())
            {
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (!plan.ContainsKey(relative) && !Preserved.Any(prefix => relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    File.Delete(file);
                    deleted++;
                }
            }
            RemoveEmpty(directory);
        }

        int written = 0;
        int same = 0;
        foreach ((string relative, string source) in plan)
        {
            string destination = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(destination) && SameContent(source, destination))
            {
                same++;
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(source, destination, true);
            written++;
        }
        string aside = Path.Combine(Path.GetTempPath(), AsideFolder);
        Directory.CreateDirectory(aside);
        foreach (string file in Directory.GetFiles(staging))
        {
            File.Move(file, Path.Combine(aside, Path.GetFileName(file)), true);
        }
        return $"[ModRoot] {root}: {written} files written, {same} unchanged, {deleted} deleted; files of the export outside Assets (reports) are in {aside}";
    }

    private static string Relative(string folder, string name) => folder + "/" + name;

    private static bool IsArt(string inside)
    {
        string name = inside.EndsWith(MetaSuffix, StringComparison.Ordinal) ? inside[..^MetaSuffix.Length] : inside;
        return ArtExtensions.Contains(Path.GetExtension(name));
    }

    private static bool SameContent(string left, string right)
    {
        FileInfo first = new(left);
        FileInfo second = new(right);
        if (first.Length != second.Length)
        {
            return false;
        }
        using FileStream a = first.OpenRead();
        using FileStream b = second.OpenRead();
        byte[] x = new byte[1 << 20];
        byte[] y = new byte[1 << 20];
        while (true)
        {
            int read = a.Read(x, 0, x.Length);
            if (read == 0)
            {
                return true;
            }
            b.ReadExactly(y, 0, read);
            if (!x.AsSpan(0, read).SequenceEqual(y.AsSpan(0, read)))
            {
                return false;
            }
        }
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
