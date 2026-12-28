namespace OneWare.Essentials.PackageManager.Compatibility;

public enum CompatibilityRecordKind
{
    MissingDependency,
    RequiresCoreUpdate,
    PluginOutdated,

    /// <summary>
    ///     The plugin has no valid <c>oneware-plugin.json</c>, usually because it was built for an older OneWare Studio.
    /// </summary>
    InvalidManifest,

    /// <summary>
    ///     The plugin uses a type or member that does not exist in this version, see <see cref="CompatibilityIssue.Detail" />.
    /// </summary>
    MissingApi
}

public record CompatibilityIssue(
    string Dependency,
    Version? Required,
    Version? Provided,
    CompatibilityRecordKind Kind,
    string? Detail = null);

public class CompatibilityReport(
    bool isCompatible,
    IReadOnlyList<CompatibilityIssue>? issues = null)
{
    private const int MaxReportedApis = 10;

    public bool IsCompatible { get; } = isCompatible;
    
    /// <summary>
    ///     One sentence that tells the user what to do, for notifications.
    /// </summary>
    public string Summary
    {
        get
        {
            if (IsCompatible) return "The extension is compatible.";
            if (StudioUpdateSuggested) return "It needs a newer version of OneWare Studio.";
            if (Issues.Count > 0 && Issues.All(x => x.Kind == CompatibilityRecordKind.MissingDependency))
                return $"It needs {string.Join(", ", Issues.Select(x => x.Dependency))}, which is not installed.";
            return "It was built for a different version of OneWare Studio. Check for an extension update.";
        }
    }

    // Compatibility report in Markdown
    public string Report
    {
        get
        {
            if (IsCompatible) 
                return " ✓ Compatible";

            var report = "⚠ ";

            if (Issues.Any(r => r.Kind == CompatibilityRecordKind.InvalidManifest))
                return report + $"This package has no valid **{PluginManifest.FileName}** and was built for an older version of **OneWare Studio**. \n\n > Please update the package.\n";

            if (StudioUpdateSuggested)
                report += "This package requires a newer Version of **OneWare Studio**! \n\n > Please update **OneWare Studio** to the latest version.\n\n";
            else if (Issues.Count > 0 && Issues.All(r => r.Kind == CompatibilityRecordKind.MissingDependency))
                report += "This package requires components that are **not available**. \n\n > Install the extensions it depends on first.\n\n";
            else
                report += "This package version appears to be outdated and is **not compatible**. \n\n";

            var versionIssues = Issues.Where(x => x.Kind != CompatibilityRecordKind.MissingApi).ToList();
            if (versionIssues.Count > 0)
            {
                report += "| Dependency | Required | Provided |\n";
                report += "|------------|----------|----------|\n";

                foreach (var issue in versionIssues)
                    report += $"| {issue.Dependency} | **{issue.Required}** | **{issue.Provided}** |\n";
            }

            var missingApis = Issues.Where(x => x.Kind == CompatibilityRecordKind.MissingApi).ToList();
            if (missingApis.Count > 0)
            {
                report += "\nIt uses APIs that this version does not provide:\n\n";

                foreach (var issue in missingApis.Take(MaxReportedApis))
                    report += $"- `{issue.Detail}` ({issue.Dependency})\n";

                if (missingApis.Count > MaxReportedApis)
                    report += $"- and {missingApis.Count - MaxReportedApis} more\n";
            }

            return report;
        }
    }

    public IReadOnlyList<CompatibilityIssue> Issues { get; } = issues ?? [];
    
    public bool StudioUpdateSuggested => Issues.Any(r => r.Kind == CompatibilityRecordKind.RequiresCoreUpdate);
}
