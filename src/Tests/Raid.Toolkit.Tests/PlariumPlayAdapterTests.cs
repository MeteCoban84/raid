using Raid.Toolkit.Loader;

namespace Raid.Toolkit.Tests;

public class PlariumPlayAdapterTests : IDisposable
{
	private readonly string TempDirectory = Path.Combine(
		Path.GetTempPath(),
		$"RaidToolkitTests-{Guid.NewGuid():N}");

	[Fact]
	public void ResolveGameInstallation_PrefersCurrentBuildLayout()
	{
		string legacyPath = CreateGameLayout("151960");
		string currentPath = CreateGameLayout("build");

		PlariumPlayAdapter.GameInfo result = Assert.IsType<PlariumPlayAdapter.GameInfo>(
			PlariumPlayAdapter.ResolveGameInstallation(
				TempDirectory,
				"151960",
				_ => "11.67.0"));

		Assert.Equal(currentPath, result.InstallPath);
		Assert.Equal("11.67.0", result.Version);
		Assert.NotEqual(legacyPath, result.InstallPath);
	}

	[Fact]
	public void ResolveGameInstallation_FallsBackToLegacyVersionLayout()
	{
		string legacyPath = CreateGameLayout("151960");

		PlariumPlayAdapter.GameInfo result = Assert.IsType<PlariumPlayAdapter.GameInfo>(
			PlariumPlayAdapter.ResolveGameInstallation(
				TempDirectory,
				"151960",
				_ => null));

		Assert.Equal(legacyPath, result.InstallPath);
		Assert.Equal("151960", result.Version);
	}

	[Fact]
	public void ResolveGameInstallation_RejectsIncompleteLayout()
	{
		Directory.CreateDirectory(Path.Combine(TempDirectory, "build"));

		PlariumPlayAdapter.GameInfo? result = PlariumPlayAdapter.ResolveGameInstallation(
			TempDirectory,
			"151960",
			_ => "11.67.0");

		Assert.Null(result);
	}

	private string CreateGameLayout(string relativePath)
	{
		string buildPath = Path.Combine(TempDirectory, relativePath);
		Directory.CreateDirectory(Path.Combine(
			buildPath,
			"Raid_Data",
			"il2cpp_data",
			"Metadata"));
		File.WriteAllText(Path.Combine(buildPath, "GameAssembly.dll"), string.Empty);
		File.WriteAllText(
			Path.Combine(
				buildPath,
				"Raid_Data",
				"il2cpp_data",
				"Metadata",
				"global-metadata.dat"),
			string.Empty);
		return buildPath;
	}

	public void Dispose()
	{
		if (Directory.Exists(TempDirectory))
			Directory.Delete(TempDirectory, recursive: true);
	}
}
