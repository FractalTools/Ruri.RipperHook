using System.Reflection;
using AssetRipper.Import.Logging;
using CUE4Parse.FileProvider.Vfs;
using CUE4Parse.UE4.Versions;
using CUE4Parse.UE4.VirtualFileSystem;
using Ruri.Hook.Core;

namespace Ruri.FModelHook.BlenderBridge;

/// <summary>
/// Where a value an install is read with is PUBLISHED rather than typed: a document on the web
/// and the JSONPath into it that names the value. The same two fields FModel keeps per game
/// directory and addressed the same way, so an endpoint a user already tested there is stated
/// here unchanged. Read by <see cref="UnrealKeyring"/>, which says why not by FModel's own.
/// </summary>
public sealed record UnrealPublication(string Url, string Path);

/// <summary>
/// One Unreal TITLE: the facts about a build that cannot be read off the build itself.
///
/// The family decoder reads every Unreal install, and everything it needs -- the archive
/// folders, the engine version, the project name -- it reads off the disk. What it cannot read
/// is what a studio did to its own archives that the engine does not: which of CUE4Parse's
/// per-studio container dialects they were cooked with, where that studio publishes the keys
/// that open them, and where its reflection schema is. A title states exactly those, as data;
/// a cipher or a container hook no data can state is named by the row and lives beside it.
/// Everything a stock unencrypted build needs is in this folder instead, and a title that needs
/// nothing extra needs no row.
///
/// A row claims an install by files THE BUILD ships, never by a folder a user named:
/// <see cref="Project"/> is the project folder's own name (the folder holding
/// <c>Content/Paks</c>) and <see cref="Markers"/> are paths under it that must all exist. So one
/// row claims the install whether the user points at the launcher folder, the install folder or
/// the project folder.
/// </summary>
public sealed record UnrealTitle
{
    /// <summary>The name this build is known by -- what the install probe reports as its product.</summary>
    public required string Product { get; init; }

    /// <summary>The project folder's own name, or empty to claim any project folder the markers fit.</summary>
    public string Project { get; init; } = string.Empty;

    /// <summary>Paths under the project folder, all of which must exist for this row to claim the install.</summary>
    public required string[] Markers { get; init; }

    /// <summary>The container dialect CUE4Parse reads this studio's archives and packages with.</summary>
    public required EGame Game { get; init; }

    /// <summary>Where this build's archive keys are published, or null for a build that needs none.</summary>
    public UnrealPublication? Keys { get; init; }

    /// <summary>Where this build's reflection schema is published: a document naming the .usmap's own url and file name.</summary>
    public UnrealPublication? Mappings { get; init; }

    /// <summary>A path under the project folder whose text IS the build's own version, or empty when it publishes none there.</summary>
    public string VersionFile { get; init; } = string.Empty;

    /// <summary>
    /// The //UE5/Main version this build's skeletal mesh SECTIONS were cooked at, for a studio
    /// that backported that layout onto an older branch and ships packages declaring no custom
    /// versions at all. Null for a build whose sections are its own engine's, which is almost
    /// every build. Applied by <see cref="UnrealSerializationDialect"/>, and deliberately narrow:
    /// it says what the sections are, not what the whole cook is.
    /// </summary>
    public FUE5MainStreamObjectVersion.Type? SkeletalMeshSectionVersion { get; init; }

    /// <summary>
    /// How many bytes one material parameter's NAME RECORD takes in this build's frozen material
    /// data, before the value that follows it. Null for a build whose record is its own engine's,
    /// which is almost every build.
    ///
    /// The engine freezes a parameter as its name, the layer index it belongs to and the
    /// association that says which -- and a studio that widened that record moved every value
    /// after it. Nothing in the cook states the width, but the frozen image's own name table does:
    /// its patches land one per parameter, so their spacing measures the record. Applied by
    /// <see cref="UnrealSerializationDialect"/> at the one read that follows from it; without it
    /// a build's scalars, vectors and textures all read their neighbour's bytes as their value and
    /// every parameter name after the first few resolves to none.
    /// </summary>
    public int? MaterialParameterRecordBytes { get; init; }

    /// <summary>
    /// The fields of frozen structures this build lays out as a LATER engine does, for a studio that
    /// backported them. Empty for almost every build. Applied by <see cref="UnrealSerializationDialect"/>
    /// at the one version check that decides each field, so every other check of the same structure
    /// still answers as the build's own engine.
    /// </summary>
    public UnrealLayoutBackport[] LayoutBackports { get; init; } = [];

    /// <summary>The cipher this build's archives are sealed with, or null for the one its <see cref="Game"/> dialect names.</summary>
    public IAesVfsReader.CustomEncryptionDelegate? Cipher { get; init; }

    /// <summary>
    /// The class of hooks this build's containers need and no field above can state, or null for
    /// almost every build. Live only while a build of this dialect is the one mounted
    /// (<see cref="UnrealTitleHooks"/>), so a hook in it never asks whose archive it is reading.
    /// </summary>
    public Type? Hooks { get; init; }

    /// <summary>
    /// Content paths this build keeps its characters under, as they read in a container path.
    /// Which folder a studio files its cast in is a fact about the build that nothing in the
    /// build states, the same kind of fact as <see cref="Markers"/> -- no character is named
    /// here, only the shelf they sit on, and a title that ships none states none.
    /// </summary>
    public string[] CharacterRoots { get; init; } = [];

    /// <summary>
    /// Which way a character asset's OWN space faces, in this engine's axes.
    ///
    /// An engine states where its axes point; it does not state which way a studio modelled its
    /// cast. A placed actor needs no such statement -- its component transform turns the mesh to
    /// the actor's forward -- but a character imported as a bare skeletal mesh has no component,
    /// so the only thing that can say which way that mesh faces is the build itself. The default
    /// is the engine's own forward, which is what an asset authored to be used without a turn
    /// faces; a studio that modelled its cast facing sideways states that here.
    ///
    /// Read by the session row, converted through <see cref="UnrealBasis"/> first, so a host is
    /// handed the facing in the basis it already works in and never has to know Unreal's axes.
    /// </summary>
    public System.Numerics.Vector3 CharacterForward { get; init; } = EngineForward;

    /// <summary>Where this engine's own forward points, in its own axes -- what an asset
    /// authored to be used without a turn faces, and what an install that states nothing about
    /// its cast is taken to mean.</summary>
    public static readonly System.Numerics.Vector3 EngineForward = new(1f, 0f, 0f);

    /// <summary>How much this row asks for before it claims an install -- how specific its claim is.</summary>
    public int Specificity => Markers.Length + (Project.Length > 0 ? 1 : 0);
}

/// <summary>One field of a frozen structure, and the later engine whose layout a studio took it from.</summary>
public sealed record UnrealLayoutBackport(Type Structure, string Field, EGame Engine);

/// <summary>
/// Marks a class that declares Unreal titles. It must expose
/// <c>public static IEnumerable&lt;UnrealTitle&gt; Titles()</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class UnrealTitlesAttribute : Attribute
{
}

/// <summary>
/// What reading the mounted build takes beyond stock CUE4Parse: the layouts its title states as data
/// (<see cref="UnrealSerializationDialect"/>), the hooks its title names, and its cipher. One build is
/// mounted at a time and only its own are live, so no title's archives are ever read through another's.
/// </summary>
public static class UnrealTitleHooks
{
    private const string Scope = "UnrealTitle";

    /// <summary>Read <paramref name="provider"/> the way its dialect's title states. Called before it opens an archive.</summary>
    public static void Enter(AbstractVfsFileProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        UnrealTitle? title = UnrealTitles.All.FirstOrDefault(row => row.Game == provider.Versions.Game);
        Leave();
        HookInlining.ReserveDeclared();
        HookManager.RunInScope(Scope, () =>
        {
            HookRegistry registry = new();
            registry.ApplyTypeHooks(typeof(UnrealSerializationDialect));
            UnrealSerializationDialect.Backport(title?.LayoutBackports ?? []);
            if (title?.Hooks is { } hooks)
            {
                registry.ApplyTypeHooks(hooks);
            }
        });
        HookBaselines.Report();
        if (title?.Cipher is { } cipher)
        {
            provider.CustomEncryption = cipher;
        }
    }

    public static void Leave() => HookManager.DisposeScope(Scope);
}

/// <summary>
/// Marks a class that publishes datasets for ONE title. It must expose
/// <c>public static string Product</c> and <c>public static void Publish()</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class UnrealTitleDatasetsAttribute : Attribute
{
}

/// <summary>
/// What a title publishes INSTEAD of the family's own. The family decoder answers for every
/// Unreal build, and for most of them that is the whole story; a studio that changed the engine
/// enough that a family answer cannot be given -- its cast is not in Blueprint actors, its design
/// tables are not packages -- states its own here, and the registry's last word wins, so the
/// replacement is the ordinary way to publish and not a special case anyone has to gate on.
///
/// Only the title that CLAIMED the open install publishes: a build is one title, and two titles'
/// answers to the same question must never both be live.
/// </summary>
public static class UnrealTitleDatasets
{
    private const string PublishMethod = "Publish";
    private const string ProductProperty = "Product";

    private static readonly HashSet<string> Published = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static void Forget()
    {
        lock (Gate)
        {
            Published.Clear();
        }
    }

    /// <summary>Let the claiming title replace what the family published, once per session.</summary>
    public static void PublishFor(string product)
    {
        if (string.IsNullOrWhiteSpace(product))
        {
            return;
        }
        lock (Gate)
        {
            if (!Published.Add(product))
            {
                return;
            }
        }
        foreach (Type type in typeof(UnrealTitleDatasets).Assembly.GetTypes())
        {
            if (type.GetCustomAttribute<UnrealTitleDatasetsAttribute>() is null)
            {
                continue;
            }
            PropertyInfo declaredProduct = type.GetProperty(ProductProperty, BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException(
                    $"[Unreal] {type.FullName} declares [{nameof(UnrealTitleDatasetsAttribute)}] but has no public static string {ProductProperty}.");
            if (!string.Equals(declaredProduct.GetValue(null) as string, product, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            MethodInfo publish = type.GetMethod(PublishMethod, BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException(
                    $"[Unreal] {type.FullName} declares [{nameof(UnrealTitleDatasetsAttribute)}] but has no public static void {PublishMethod}().");
            publish.Invoke(null, null);
            Logger.Info(LogCategory.Import, $"[Unreal] {product} publishes its own datasets.");
        }
    }
}

/// <summary>
/// Which title an install IS, and what that title publishes about it. Rows are declared where a
/// studio's container knowledge already lives -- the private game hooks compiled into this same
/// assembly -- and are found by attribute, so adding a title is a new file there and no edit
/// here.
/// </summary>
public static class UnrealTitles
{
    private const string TitlesMethod = "Titles";

    private static readonly Dictionary<string, Claim?> Claimed = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static UnrealTitle[]? declared;

    /// <summary>A title, and the project folder of the install it claimed.</summary>
    public sealed record Claim(UnrealTitle Title, string ProjectFolder)
    {
        /// <summary>The build's own version as the title says to read it, or empty when it states none.</summary>
        public string Version
        {
            get
            {
                if (Title.VersionFile.Length == 0)
                {
                    return string.Empty;
                }
                string path = System.IO.Path.Combine(ProjectFolder, Title.VersionFile);
                try
                {
                    return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
                }
                catch (IOException)
                {
                    return string.Empty;
                }
            }
        }
    }

    /// <summary>Every declared title, most specific claim first.</summary>
    public static IReadOnlyList<UnrealTitle> All
    {
        get
        {
            lock (Gate)
            {
                return declared ??= Discover();
            }
        }
    }

    /// <summary>The title this install is, or null when no row claims it.</summary>
    public static UnrealTitle? For(string gameRoot) => Of(gameRoot)?.Title;

    /// <summary>The claim over this install -- the title, and the project folder it was recognised in.</summary>
    public static Claim? Of(string gameRoot)
    {
        if (string.IsNullOrWhiteSpace(gameRoot))
        {
            return null;
        }
        string root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(gameRoot));
        lock (Gate)
        {
            if (Claimed.TryGetValue(root, out Claim? found))
            {
                return found;
            }
        }
        Claim? claim = Match(root);
        lock (Gate)
        {
            Claimed[root] = claim;
        }
        if (claim is not null)
        {
            string version = claim.Version;
            Logger.Info(LogCategory.Import,
                $"[Unreal] '{root}' is {claim.Title.Product} ({claim.Title.Game}), project "
                + $"'{System.IO.Path.GetFileName(claim.ProjectFolder)}'{(version.Length > 0 ? $", build {version}" : string.Empty)}.");
        }
        return claim;
    }

    private static Claim? Match(string root)
    {
        foreach (string pakFolder in UnrealInstall.PakFolders(root))
        {
            string? project = UnrealInstall.ProjectFolder(pakFolder);
            if (project is null)
            {
                continue;
            }
            foreach (UnrealTitle title in All)
            {
                if (Claims(title, project))
                {
                    return new Claim(title, project);
                }
            }
        }
        return null;
    }

    private static bool Claims(UnrealTitle title, string projectFolder)
    {
        if (title.Specificity == 0)
        {
            return false;
        }
        if (title.Project.Length > 0 &&
            !System.IO.Path.GetFileName(projectFolder).Equals(title.Project, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        foreach (string marker in title.Markers)
        {
            string path = System.IO.Path.Combine(projectFolder, marker);
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                return false;
            }
        }
        return true;
    }

    private static UnrealTitle[] Discover()
    {
        List<UnrealTitle> rows = new();
        foreach (Type type in typeof(UnrealTitles).Assembly.GetTypes())
        {
            if (type.GetCustomAttribute<UnrealTitlesAttribute>() is null)
            {
                continue;
            }
            MethodInfo method = type.GetMethod(TitlesMethod, BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException(
                    $"[Unreal] {type.FullName} declares [{nameof(UnrealTitlesAttribute)}] but has no "
                    + $"public static IEnumerable<{nameof(UnrealTitle)}> {TitlesMethod}().");
            IEnumerable<UnrealTitle> declaredRows = method.Invoke(null, null) as IEnumerable<UnrealTitle>
                ?? throw new InvalidOperationException(
                    $"[Unreal] {type.FullName}.{TitlesMethod} must return IEnumerable<{nameof(UnrealTitle)}>.");
            rows.AddRange(declaredRows);
        }
        rows.Sort(static (left, right) => right.Specificity.CompareTo(left.Specificity));
        return rows.ToArray();
    }
}
