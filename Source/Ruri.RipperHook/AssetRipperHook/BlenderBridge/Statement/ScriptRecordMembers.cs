namespace Ruri.RipperHook.BlenderBridge.Statements;

/// <summary>The names a script record states itself by, and the kinds of its rows and references: the one place they are
/// written, so that the record and whoever reads it are cut from the same words. The fields of a script are not here -- they
/// carry the names the game's own scripts give them.</summary>
public static class ScriptRecordMembers
{
    public const string Key = "Key";
    public const string Root = "Root";
    public const string Path = "Path";
    public const string PathOrdinal = "PathOrdinal";
    public const string Class = "Class";
    public const string Namespace = "Namespace";
    public const string Assembly = "Assembly";
    public const string ClassOrdinal = "ClassOrdinal";
    public const string Enabled = "Enabled";
    public const string Name = "Name";
    public const string Container = "Container";
    public const string Fields = "Fields";
    public const string Json = "Json";
    public const string Unreadable = "Unreadable";
    public const string Kind = "Kind";

    public const string ComponentRow = "component";
    public const string AssetRow = "asset";

    public const string NodeReference = "node";
    public const string AssetReference = "asset";
    public const string NoReference = "none";

    public const string EnabledField = "m_Enabled";
}
