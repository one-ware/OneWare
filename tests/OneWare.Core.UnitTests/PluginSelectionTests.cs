using NSubstitute;
using OneWare.Core.ModuleLogic;
using OneWare.Core.Services;
using OneWare.Essentials.PackageManager.Compatibility;
using OneWare.Essentials.Services;
using Xunit;

namespace OneWare.Core.UnitTests;

public sealed class PluginSelectionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("oneware-plugins-").FullName;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    private string CreatePlugin(string relativePath, string? id)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(path);
        // Requires an assembly nobody provides, so PluginService does not try to load it
        var idLine = id == null ? "" : $"\"id\": \"{id}\", ";
        File.WriteAllText(Path.Combine(path, PluginManifest.FileName),
            $"{{ \"manifestVersion\": 1, {idLine}\"dependencies\": {{ \"Missing.Assembly\": \"1.0\" }} }}");
        return path;
    }

    private PluginService CreateService()
    {
        var paths = Substitute.For<IPaths>();
        paths.SessionDirectory.Returns(Path.Combine(_root, "session"));
        paths.PluginsDirectory.Returns(Path.Combine(_root, "installed"));
        var catalog = new OneWareModuleCatalog();
        return new PluginService(catalog, new OneWareModuleManager(catalog), new ModuleServiceRegistry(), paths,
            Substitute.For<IApplicationStateService>(), Substitute.For<IBinaryCacheService>());
    }

    [Fact]
    public void SelectPlugins_ModuleReplacesInstalledPluginWithTheSameId()
    {
        var module = CreatePlugin("dev/bin/net11.0", "My.Plugin");
        var installed = CreatePlugin("installed/my.plugin", null);
        var other = CreatePlugin("installed/Other", null);

        Assert.Equal([module, other], PluginAssemblyLoader.SelectPlugins([module], [installed, other]));
    }

    [Fact]
    public void SelectPlugins_KeepsAllInstalledPlugins()
    {
        // Installed folders are the package ids and always unique, manifest ids may be wrong
        var first = CreatePlugin("installed/A", "Copied.Id");
        var second = CreatePlugin("installed/B", "Copied.Id");

        Assert.Equal([first, second], PluginAssemblyLoader.SelectPlugins([], [first, second]));
    }

    [Fact]
    public void GetPluginId_FallsBackToTheFolderName()
    {
        Assert.Equal("NoId", PluginAssemblyLoader.GetPluginId(CreatePlugin("NoId", null) + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void ParseModulePaths_SplitsAndResolvesPaths()
    {
        Assert.Equal([Path.GetFullPath("a"), Path.GetFullPath("b")], PluginAssemblyLoader.ParseModulePaths(" a; b;"));
        Assert.Empty(PluginAssemblyLoader.ParseModulePaths(null));
    }

    [Fact]
    public void RemovePlugin_KeepsTheFolderOfADevelopmentBuild()
    {
        var service = CreateService();
        var module = service.AddPlugin(CreatePlugin("dev/bin/net11.0", "My.Plugin"));
        var installed = service.AddPlugin(CreatePlugin("installed/Package.Id", "Assembly.Name"));

        Assert.Equal("My.Plugin", module.Id);
        Assert.Equal("Package.Id", installed.Id);

        service.RemovePlugin(module);
        service.RemovePlugin(installed);

        Assert.True(Directory.Exists(module.Path));
        Assert.False(Directory.Exists(installed.Path));
        Assert.Empty(service.InstalledPlugins);
    }
}
