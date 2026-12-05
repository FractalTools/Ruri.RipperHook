namespace Ruri.RipperHook.CLI;

internal static class UnityProject
{
    private const string AssetsDirectoryName = "Assets";
    private const string ProjectSettingsDirectoryName = "ProjectSettings";

    public static bool IsRoot(string path)
    {
        return Directory.Exists(Path.Combine(path, AssetsDirectoryName))
            && Directory.Exists(Path.Combine(path, ProjectSettingsDirectoryName));
    }
}
