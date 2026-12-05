using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using Ruri.Hook.Attributes;
using Ruri.Hook.Core;

namespace Ruri.RipperHook.BlenderBridge.Install;

/// <summary>
/// What ONE Unity player says it is, read off the player itself. Every field here comes from
/// that player's own PlayerSettings or its serialized header, so a decoder joins to an install
/// by string equality with nothing translating in between -- except a placeholder productName,
/// which reads as the game that states it (<see cref="ReportedAsAttribute"/>).
/// </summary>
public sealed class PlayerIdentity
{
    public required string DataFolder { get; init; }

    /// <summary>PlayerSettings.companyName, exactly as the build spells it.</summary>
    public required string Company { get; init; }

    /// <summary>PlayerSettings.productName -- the game's own word for itself, and a decoder's GameName.</summary>
    public required string Product { get; init; }

    /// <summary>PlayerSettings.bundleVersion -- the game's own version, "" when it states none.</summary>
    public required string GameVersion { get; init; }

    /// <summary>The engine version this player's own files state -- the Unity version for a Unity build.</summary>
    public required string EngineVersion { get; init; }

    /// <summary>
    /// The engine FAMILY this player runs on (<see cref="UnityEngineFamily"/> for a Unity build),
    /// spelled as the <see cref="GameType"/> member a family-wide decoder declares. What a host
    /// resolves a decoder by when the product itself declares none, and what selects the host's
    /// engine-level panels.
    /// </summary>
    public required string Engine { get; init; }

    public const string UnityEngineFamily = "Unity";
}

/// <summary>
/// Which game a folder holds, read from the ONE file every Unity player publishes about
/// itself: <c>globalgamemanagers</c> in its data folder. Its serialized header states the
/// engine version and its first object IS PlayerSettings, which states the company, the
/// product and the game's own version. No bundle scan, no cabmap, no decoder, no guessing
/// from folder names a repacker chose, and no second copy of these fields anywhere.
///
/// A build that transforms what it publishes (EXILIUM does) is undone first by whichever
/// game declared that transform (<see cref="InstallVersionReaderAttribute"/>) -- asked without
/// any game being selected, because reading this file is what selects the game.
///
/// One install routinely ships several players (a game, its VR build, its studio), so this
/// answers with all of them and <see cref="Project"/> picks the one the install IS.
/// </summary>
public static class InstallProbe
{
    private const string DataSuffix = "_Data";
    private const string EngineSettingsName = "globalgamemanagers";
    private const string TryDecryptMethod = "TryDecrypt";
    private const string ProbeMethod = "Probe";
    private const int PlayerSettingsClassID = 129;
    private const int MaxStringLength = 128;
    private const string AndroidStructureType = "AssetRipper.Import.Platforms.AndroidGameStructure, AssetRipper.Import";

    public static List<PlayerIdentity> Read(string gameRoot)
    {
        List<PlayerIdentity> players = new();
        if (string.IsNullOrWhiteSpace(gameRoot) || !Directory.Exists(gameRoot))
        {
            return players;
        }

        foreach (string dataFolder in Directory.EnumerateDirectories(gameRoot, "*" + DataSuffix)
                     .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
                     .Concat(AndroidDataFolders(gameRoot)))
        {
            PlayerIdentity? identity = ReadPlayer(dataFolder);
            if (identity is not null)
            {
                players.Add(identity);
            }
        }
        foreach (Type probe in HookCatalog.InstallProbes)
        {
            players.AddRange(ProbeOther(probe, gameRoot));
        }
        return players;
    }

    /// <summary>
    /// Ask ONE other engine's probe what it recognises under the folder. A probe that throws
    /// on a folder that is not its engine's install is a probe bug, so that is not swallowed;
    /// only the missing-method contract violation is named explicitly.
    /// </summary>
    private static IEnumerable<PlayerIdentity> ProbeOther(Type probe, string gameRoot)
    {
        MethodInfo method = probe.GetMethod(ProbeMethod, BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException(
                $"[InstallProbe] {probe.FullName} declares [InstallProbe] but has no "
                + $"public static IEnumerable<PlayerIdentity> {ProbeMethod}(string gameRoot).");
        object? result = method.Invoke(null, new object[] { gameRoot });
        return result as IEnumerable<PlayerIdentity>
            ?? throw new InvalidOperationException(
                $"[InstallProbe] {probe.FullName}.{ProbeMethod} must return IEnumerable<PlayerIdentity>.");
    }

    /// <summary>
    /// The install a path lies in: the nearest folder, from the path itself upward, that publishes a player
    /// (<see cref="Read"/> answers at least one). A chunk or bundle read straight out of an install is still that
    /// install's, and what the install states beside its content -- its identity, its code image -- is read from
    /// there. A path no install holds answers null: it is loose content with no install behind it.
    /// </summary>
    public static string? RootOf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string full = Path.GetFullPath(path);
        for (string? folder = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
             !string.IsNullOrEmpty(folder);
             folder = Path.GetDirectoryName(folder))
        {
            if (Read(folder).Count > 0)
            {
                return folder;
            }
        }
        return null;
    }

    /// <summary>
    /// The ONE player an install is. A project's extra builds are named after it: either its
    /// companyName ends with the product ("illusion\Koikatu" ships "Koikatu" plus "CharaStudio"),
    /// or the product is the one the others extend ("KoikatsuSunshine" owns "KoikatsuSunshine_VR").
    /// </summary>
    public static PlayerIdentity? Project(string gameRoot)
    {
        List<PlayerIdentity> players = Read(gameRoot);
        List<PlayerIdentity> unity = players.FindAll(static player => player.Engine == PlayerIdentity.UnityEngineFamily);
        if (unity.Count == 0)
        {
            return players.FirstOrDefault();
        }
        if (unity.Count == 1)
        {
            return unity[0];
        }
        return NamedByCompany(unity) ?? PrefixOwner(unity);
    }

    /// <summary>
    /// The decoder id the install under <paramref name="gameRoot"/> is read through, or "" when
    /// the identity it states is one no decoder claims (a plain Unity build needs none).
    ///
    /// <para>The two facts a host must never spell for itself, composed once: which player the
    /// install IS (<see cref="Project"/>), and which decoder that identity resolves to
    /// (<see cref="HookCatalog.Resolve(string, string, string, string)"/>). Every host that
    /// opens a folder resolves it the same way because they all end up here -- a host that
    /// composes these two itself is a second answer to "which game is this", and the two drift
    /// the moment either rule changes.</para>
    /// </summary>
    public static string ResolveDecoder(string gameRoot)
    {
        PlayerIdentity? project = Project(gameRoot);
        if (project is null)
        {
            return string.Empty;
        }
        return HookCatalog.Resolve(project.Product, project.GameVersion, project.EngineVersion, project.Engine)?.Id
               ?? string.Empty;
    }

    private static PlayerIdentity? ReadPlayer(string dataFolder)
    {
        string path = Path.Combine(dataFolder, EngineSettingsName);
        if (!File.Exists(path))
        {
            return null;
        }

        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch
        {
            return null;
        }

        SerializedFile? file = Parse(data, path);
        if (file is null)
        {
            foreach (Type reader in HookCatalog.EngineFileReaders)
            {
                if (Undo(reader, data))
                {
                    file = Parse(data, path);
                    break;
                }
            }
        }
        if (file is null)
        {
            return null;
        }

        ObjectInfo settings = default;
        bool found = false;
        foreach (ObjectInfo candidate in file.Objects)
        {
            if (candidate.ClassID == PlayerSettingsClassID)
            {
                settings = candidate;
                found = true;
                break;
            }
        }
        if (!found)
        {
            return null;
        }

        List<string> texts = ReadStrings(settings.ObjectData);
        if (texts.Count < 2)
        {
            return null;
        }

        return new PlayerIdentity
        {
            DataFolder = dataFolder,
            Company = texts[0],
            Product = ProductOf(texts[0], texts[1]),
            GameVersion = texts.Skip(2).FirstOrDefault(IsVersionShaped) ?? string.Empty,
            EngineVersion = file.Version.ToString(),
            Engine = PlayerIdentity.UnityEngineFamily,
        };
    }

    /// <summary>
    /// The game a player names: its own productName, unless a <see cref="GameType"/> member states that
    /// companyName and productName as its packaging placeholder (<see cref="ReportedAsAttribute"/>).
    /// </summary>
    private static string ProductOf(string company, string product)
    {
        return typeof(GameType).GetFields(BindingFlags.Public | BindingFlags.Static)
            .SingleOrDefault(game => game.GetCustomAttribute<ReportedAsAttribute>() is { } report &&
                                     report.Company == company && report.Product == product)
            ?.Name ?? product;
    }

    private static IReadOnlyList<string> AndroidDataFolders(string gameRoot)
    {
        if (!IsAndroidStructure(null, gameRoot, LocalFileSystem.Instance))
        {
            return [];
        }
        return ((PlatformGameStructure)CreateAndroidStructure(gameRoot, null, LocalFileSystem.Instance)).DataPaths;
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "IsAndroidStructure")]
    private static extern bool IsAndroidStructure([UnsafeAccessorType(AndroidStructureType)] object? structure, string path, FileSystem fileSystem);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    [return: UnsafeAccessorType(AndroidStructureType)]
    private static extern object CreateAndroidStructure(string rootPath, string? obbPath, FileSystem fileSystem);

    private static SerializedFile? Parse(byte[] data, string path)
    {
        try
        {
            return SchemeReader.ReadFile(data, path, Path.GetFileName(path)) as SerializedFile;
        }
        catch
        {
            return null;
        }
    }

    private static bool Undo(Type reader, byte[] data)
    {
        MethodInfo method = reader.GetMethod(TryDecryptMethod, BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException(
                $"[InstallProbe] {reader.FullName} declares [InstallVersionReader] but has no "
                + $"public static bool {TryDecryptMethod}(byte[] data).");
        try
        {
            return method.Invoke(null, new object[] { data }) is true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The length-prefixed strings inside ONE object, in the order it wrote them. PlayerSettings
    /// opens with companyName then productName, and states bundleVersion a little further on;
    /// everything between is fixed-size, so walking the object's own bytes needs no offset and no
    /// layout. Bounded by the object -- this is not a search through the file.
    /// </summary>
    private static List<string> ReadStrings(byte[] data)
    {
        List<string> found = new();
        int at = 0;
        while (at + 4 < data.Length && found.Count < 8)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
            if (length > 0 && length <= MaxStringLength && at + 4 + length <= data.Length &&
                IsPrintable(data.AsSpan(at + 4, length)))
            {
                found.Add(Encoding.ASCII.GetString(data, at + 4, length));
                at += 4 + length;
                at += (4 - (at & 3)) & 3;
                continue;
            }
            at += 4;
        }
        return found;
    }

    private static bool IsPrintable(ReadOnlySpan<byte> text)
    {
        foreach (byte character in text)
        {
            if (character < 0x20 || character > 0x7e)
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsVersionShaped(string text)
    {
        if (text.Length == 0 || !char.IsDigit(text[0]) || !text.Contains('.'))
        {
            return false;
        }
        foreach (char character in text)
        {
            if (!char.IsLetterOrDigit(character) && character != '.')
            {
                return false;
            }
        }
        return true;
    }

    private static PlayerIdentity? NamedByCompany(List<PlayerIdentity> players)
    {
        List<string> companies = players
            .Where(static player => player.Company.Length > 0)
            .Select(static player => Squashed(player.Company))
            .ToList();

        foreach (PlayerIdentity player in players)
        {
            string key = Squashed(player.Product);
            if (key.Length > 0 && companies.Any(company => company.EndsWith(key, StringComparison.Ordinal)))
            {
                return player;
            }
        }
        return null;
    }

    private static PlayerIdentity? PrefixOwner(List<PlayerIdentity> players)
    {
        return players
            .OrderByDescending(player => players.Count(other =>
                !ReferenceEquals(other, player) && other.Product.StartsWith(player.Product, StringComparison.Ordinal)))
            .ThenBy(static player => player.Product.Length)
            .ThenBy(static player => player.Product, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static string Squashed(string text)
    {
        return new string(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }
}
