using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace OneWare.Studio.Desktop.UnitTests;

/// <summary>
///     Plugins compile against the package versions listed in <c>OneWare.Plugin.Sdk/Sdk/HostPackages.props</c> and do not
///     ship these packages. The list has to match what OneWare Studio really ships.
/// </summary>
public class PluginSdkHostPackagesTests
{
    private const string UpdateVariable = "ONEWARE_UPDATE_HOST_PACKAGES";

    // Only referenced in Debug builds, so released versions do not provide it
    private static readonly HashSet<string> DebugOnlyPackages =
        new(StringComparer.OrdinalIgnoreCase) { "AvaloniaUI.DiagnosticsSupport" };

    [Fact]
    public void HostPackagesMatchTheStudioDependencies()
    {
        var root = GetRepositoryRoot();
        var propsFile = Path.Combine(root, "src", "OneWare.Plugin.Sdk", "Sdk", "HostPackages.props");
        var expected = ReadStudioPackages(Path.Combine(root, "studio", "OneWare.Studio.Desktop", "obj",
            "project.assets.json"));

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
            File.WriteAllText(propsFile, Render(expected));

        var actual = XDocument.Load(propsFile).Descendants("OneWareHostPackage")
            .Select(x => $"{x.Attribute("Include")!.Value}/{x.Attribute("Version")!.Value}")
            .ToList();

        Assert.True(File.ReadAllText(propsFile).ReplaceLineEndings("\n") == Render(expected),
            $"HostPackages.props is outdated. Run this test with {UpdateVariable}=1 to update it. Differences: " +
            string.Join(", ", expected.Except(actual).Concat(actual.Except(expected))));
    }

    private static string GetRepositoryRoot([CallerFilePath] string file = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
    }

    private static List<string> ReadStudioPackages(string assetsFile)
    {
        using var assets = JsonDocument.Parse(File.ReadAllText(assetsFile));

        // The target without a runtime identifier contains the packages of all platforms
        var libraries = assets.RootElement.GetProperty("targets").EnumerateObject()
            .First(x => !x.Name.Contains('/')).Value.EnumerateObject()
            .ToDictionary(x => x.Name.Split('/')[0], x => x, StringComparer.OrdinalIgnoreCase);

        var framework = assets.RootElement.GetProperty("project").GetProperty("frameworks").EnumerateObject().First();
        var queue = new Queue<string>(libraries.Values
            .Where(x => x.Value.GetProperty("type").GetString() == "project").Select(x => x.Name.Split('/')[0]));
        if (framework.Value.TryGetProperty("dependencies", out var direct))
            foreach (var dependency in direct.EnumerateObject())
                queue.Enqueue(dependency.Name);

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var packages = new List<string>();

        while (queue.TryDequeue(out var name))
        {
            if (DebugOnlyPackages.Contains(name) || !visited.Add(name) ||
                !libraries.TryGetValue(name, out var library)) continue;

            if (library.Value.GetProperty("type").GetString() == "package") packages.Add(library.Name);
            if (!library.Value.TryGetProperty("dependencies", out var dependencies)) continue;
            foreach (var dependency in dependencies.EnumerateObject()) queue.Enqueue(dependency.Name);
        }

        packages.Sort(StringComparer.OrdinalIgnoreCase);
        return packages;
    }

    private static string Render(IReadOnlyList<string> packages)
    {
        var avaloniaVersion = packages.Single(x => x.StartsWith("Avalonia/", StringComparison.Ordinal)).Split('/')[1];
        var builder = new StringBuilder();
        builder.Append("<Project>\n")
            .Append("    <!--\n")
            .Append("        Packages OneWare Studio ships. Generated, do not edit: run PluginSdkHostPackagesTests with\n")
            .Append("        ").Append(UpdateVariable).Append("=1 after changing a dependency.\n")
            .Append("    -->\n")
            .Append("    <PropertyGroup>\n")
            .Append("        <!-- For Avalonia packages OneWare Studio does not ship, for example Avalonia.Headless.XUnit -->\n")
            .Append("        <OneWareAvaloniaVersion>").Append(avaloniaVersion).Append("</OneWareAvaloniaVersion>\n")
            .Append("    </PropertyGroup>\n")
            .Append("    <ItemGroup>\n");
        foreach (var package in packages)
        {
            var parts = package.Split('/');
            builder.Append($"        <OneWareHostPackage Include=\"{parts[0]}\" Version=\"{parts[1]}\"/>\n");
        }

        return builder.Append("    </ItemGroup>\n</Project>\n").ToString();
    }
}
