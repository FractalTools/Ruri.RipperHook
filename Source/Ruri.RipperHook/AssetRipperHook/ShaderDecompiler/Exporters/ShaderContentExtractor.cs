using AssetRipper.Assets;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Shaders;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;

namespace Ruri.RipperHook.AR;

public sealed class ShaderContentExtractor
{
	public static ShaderContentExtractor Instance { get; } = new();

	private static readonly SimpleShaderExporter SimpleExporter = new();
	private static readonly ShaderRuriDecompileExporter DecompiledExporter = new();

	public bool Export(IUnityObjectBase asset, string filePath, FileSystem fileSystem)
	{
		MinimalExportContainer container = new(asset.Collection);
		if (SimpleExporter.TryCreateCollection(asset, out _))
		{
			return SimpleExporter.Export(container, asset, filePath, fileSystem);
		}

		return DecompiledExporter.Export(container, asset, filePath, fileSystem);
	}

	private sealed class MinimalExportContainer(AssetRipper.Assets.Collections.AssetCollection file) : IExportContainer
	{
		public long GetExportID(IUnityObjectBase asset) => ExportIdHandler.GetMainExportID(asset);

		public AssetType ToExportType(Type type) => AssetType.Meta;

		public MetaPtr CreateExportPointer(IUnityObjectBase asset) => new(GetExportID(asset));

		public UnityGuid ScenePathToGUID(string name) => default;

		public bool IsSceneDuplicate(int sceneID) => false;

		public AssetRipper.Assets.Collections.AssetCollection File => file;

		public UnityVersion ExportVersion => file.Version;
	}
}
