namespace OneWare.UniversalFpgaProjectSystem.Services;

/// <summary>
///     UI extension points of the FPGA tooling, used like <see cref="OneWare.Essentials.Services.UiExtensionPoints" />.
/// </summary>
public static class FpgaUiExtensionPoints
{
    /// <summary>Menu of the compile button.</summary>
    public const string CompileMenu = "UniversalFpgaToolBar_CompileMenuExtension";

    /// <summary>Menu of the constraint editor button.</summary>
    public const string PinPlannerMenu = "UniversalFpgaToolBar_PinPlannerMenuExtension";

    /// <summary>Configuration area of the download button.</summary>
    public const string DownloaderConfiguration = "UniversalFpgaToolBar_DownloaderConfigurationExtension";

    /// <summary>Top right area of the constraint editor window.</summary>
    public const string PinPlannerWindowTopRight = "CompileWindow_TopRightExtension";
}
