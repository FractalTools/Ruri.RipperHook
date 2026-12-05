using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Logging;
using AssetRipper.IO.Files;
using AssetRipper.Processing;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class AzureNihilEnginePostExporter(AzureNihilEngineMapping mapping, GapReport gaps) : IPostExporter
{
    private const string MetaExtension = ".meta";

    public void DoPostExport(GameData gameData, FullConfiguration settings, FileSystem fileSystem)
    {
        string root = settings.ProjectRootPath;
        int metas = 0;
        int payloads = 0;
        foreach (UnityYamlAssetCollection collection in gameData.GameBundle.FetchAssetCollections().OfType<UnityYamlAssetCollection>())
        {
            ProjectEntry entry = collection.Entry;
            string target = fileSystem.Path.Join(root, entry.RelativePath);
            switch (entry.Kind)
            {
                case ProjectFileKind.Folder:
                    fileSystem.Directory.Create(target);
                    break;
                case ProjectFileKind.Payload:
                    fileSystem.Directory.Create(fileSystem.Path.GetDirectoryName(target));
                    using (Stream source = fileSystem.File.OpenRead(entry.AbsolutePath))
                    using (Stream destination = fileSystem.File.Create(target))
                    {
                        source.CopyTo(destination);
                    }
                    payloads++;
                    break;
            }
            if (entry.WritesMeta && HasOutput(entry))
            {
                WriteMeta(entry, fileSystem.Path.Join(root, entry.OutputRelativePath), fileSystem);
                metas++;
            }
        }
        Logger.Info(LogCategory.Export, $"[AzureNihilEngine] wrote {metas} meta file(s) and copied {payloads} payload file(s)");

        int unresolved = ReferenceLedger.Report(gaps);
        int collisions = NameCaseGuard.Report(gaps);
        int refused = SkeletonPlans.Report(gaps);
        int clipRefusals = gaps.CountOf(GapCategories.ClipRefused);
        int unclaimed = gaps.CountOf(GapCategories.IgnoredField);
        int listedReferences = gaps.CountOf(GapCategories.ListedReference);
        string reportPath = AzureNihilEngineSession.GapReportPath ?? fileSystem.Path.Join(settings.ExportRootPath, GapReport.FileName);
        gaps.Write(fileSystem, reportPath);
        Logger.Info(LogCategory.Export, $"[AzureNihilEngine] gap report written to {reportPath}");
        if (unresolved > 0 || collisions > 0 || refused > 0 || clipRefusals > 0 || unclaimed > 0 || listedReferences > 0)
        {
            throw new InvalidDataException($"[AzureNihilEngine] the data is refused: {unresolved} unresolved references, {collisions} name pairs that differ only by case, {refused} skeleton mapping refusals, {clipRefusals} clip refusals, {unclaimed} source field values neither claimed by a row nor listed as ignored, {listedReferences} listed-as-ignored field values that hold a reference to another file; listed under unresolvedReferences, caseCollidingNames, skeletonRefused, clipRefused, ignoredFields and listedIgnoreReferences in {reportPath}");
        }
    }

    private static bool HasOutput(ProjectEntry entry)
    {
        return entry.Kind == ProjectFileKind.Payload || entry.ConvertedRelativePath is not null;
    }

    private void WriteMeta(ProjectEntry entry, string target, FileSystem fileSystem)
    {
        fileSystem.Directory.Create(fileSystem.Path.GetDirectoryName(target));
        fileSystem.File.WriteAllBytes(target + MetaExtension, MetaJson.Write(entry.OutputMeta ?? entry.Meta, mapping));
    }
}
