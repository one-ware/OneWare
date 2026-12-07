using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using OneWare.Essentials.Extensions;
using OneWare.Essentials.Models;
using OneWare.ProjectSystem.Models;
using OneWare.UniversalFpgaProjectSystem.Services;

namespace OneWare.UniversalFpgaProjectSystem.Models;

public class UniversalFpgaProjectRoot : UniversalProjectRoot
{
    public const string ProjectFileExtension = ".fpgaproj";
    public const string ProjectType = "UniversalFPGAProject";
    
    public UniversalFpgaProjectRoot(string projectFilePath) : base(projectFilePath)
    {
        // "fpga" was the legacy key for the board; alias it so old plugins that call
        // Properties.GetString("fpga") continue to receive the migrated "board" value.
        Properties.RegisterAlias("fpga", "board");

        RegisterProjectEntryModification(x =>
        {
            if (x is IProjectFile file && IsTestBench(file.RelativePath))
            {
                x.AddTag("TestBench", new ProjectExplorerTag("Testbench", ProjectExplorerTagKind.Success,
                    "Simulation testbench"));
            }
            else
            {
                x.RemoveTag("TestBench");
            }
        });

        RegisterProjectEntryModification(x =>
        {
            if (x is IProjectFile file && IsTopEntityFile(file))
            {
                x.AddTag("TopEntity", new ProjectExplorerTag("Top", ProjectExplorerTagKind.Accent,
                    "Top entity of the design"));
            }
            else
            {
                x.RemoveTag("TopEntity");
            }
        });
        
        RegisterProjectEntryModification(x =>
        {
            if (x is IProjectFile file && IsCompileExcluded(file.RelativePath))
            {
                x.TextOpacity = 0.5f;
            }
            else
            {
                x.TextOpacity = 1.0f;
            }
        });
    }

    public override string ProjectTypeId => ProjectType;

    /// <summary>
    /// The name of the top-level entity or module.
    /// Stored as <c>topEntity</c>.
    /// </summary>
    public string? TopEntity
    {
        get => Properties.GetString("topEntity");
        set => Properties.SetString("topEntity", value);
    }

    /// <summary>
    /// Relative path of the file that contains the current <see cref="TopEntity"/>.
    /// This is a runtime-only cache (not persisted) and is used to display the top entity
    /// indicator on the file that contains the top-level entity.
    /// </summary>
    public string? TopEntityFilePath
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateAllModifications();
        }
    }

    public string? Toolchain
    {
        get => Properties.GetString("toolchain");
        set => Properties.SetString("toolchain", value);
    }

    public string? Loader
    {
        get => Properties.GetString("loader");
        set => Properties.SetString("loader", value);
    }

    /// <summary>
    /// The selected hardware board (evaluation board) for this project.
    /// Stored as <c>board</c> in the project file; old files using <c>fpga</c> are migrated automatically.
    /// </summary>
    public string? Board
    {
        get => Properties.GetString("board");
        set => Properties.SetString("board", value);
    }

    /// <summary>
    /// Source of the I/O nodes shown in the constraint editor.
    /// Stored as <c>pinPlanningSource</c> (<c>rtl</c> or <c>netlist</c>); missing means <see cref="FpgaPinPlanningSource.Rtl"/>.
    /// </summary>
    public FpgaPinPlanningSource PinPlanningSource
    {
        get => string.Equals(Properties.GetString("pinPlanningSource"), "netlist", StringComparison.OrdinalIgnoreCase)
            ? FpgaPinPlanningSource.Netlist
            : FpgaPinPlanningSource.Rtl;
        set
        {
            if (value == FpgaPinPlanningSource.Netlist)
                Properties.SetString("pinPlanningSource", "netlist");
            else
                Properties.RemoveValue("pinPlanningSource", out _);
        }
    }

    /// <summary>
    /// Returns true if the file at <paramref name="relativePath"/> contains the current <see cref="TopEntity"/>
    /// (see <see cref="TopEntityFilePath"/>).
    /// </summary>
    public bool IsTopEntityFile(string relativePath)
    {
        return TopEntityFilePath != null && relativePath.EqualPaths(TopEntityFilePath);
    }

    /// <summary>
    /// Returns true if <paramref name="file"/> contains the current <see cref="TopEntity"/>.
    /// </summary>
    public bool IsTopEntityFile(IProjectFile file)
    {
        return IsTopEntityFile(file.RelativePath);
    }

    public bool IsTestBench(string relativePath)
    {
        return Properties.IsIncludedPathHelper(relativePath, "testBenches");
    }

    public void AddTestBench(string relativePath)
    {
        Properties.AddIncludedPathHelper(relativePath, "testBenches");
    }

    public void RemoveTestBench(string relativePath)
    {
        Properties.RemoveIncludedPathHelper(relativePath, "testBenches");
    }

    public bool IsCompileExcluded(string relativePath)
    {
        return Properties.IsIncludedPathHelper(relativePath, "compileExcluded");
    }

    public void AddCompileExcluded(string relativePath)
    {
        Properties.AddIncludedPathHelper(relativePath, "compileExcluded");
    }

    public void RemoveCompileExcluded(string relativePath)
    {
        Properties.RemoveIncludedPathHelper(relativePath, "compileExcluded");
    }

    protected override IProjectFolder ConstructNewProjectFolder(string path, IProjectFolder topFolder)
    {
        return new FpgaProjectFolder(path, topFolder);
    }

    protected override IProjectFile ConstructNewProjectFile(string path, IProjectFolder topFolder)
    {
        return new FpgaProjectFile(path, topFolder);
    }
}
