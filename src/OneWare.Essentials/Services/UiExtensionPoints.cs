namespace OneWare.Essentials.Services;

/// <summary>
///     Places in the application that show controls registered with <see cref="IWindowService.RegisterUiExtension" />.
/// </summary>
public static class UiExtensionPoints
{
    /// <summary>Project selection of the main toolbar.</summary>
    public const string ProjectSelector = "MainWindow_ProjectSelectorExtension";

    /// <summary>
    ///     Next to the project selection, only shown by the compact window layout. Use it for things the classic
    ///     layout already shows somewhere else.
    /// </summary>
    public const string CompactToolBar = "MainWindow_CompactToolBarExtension";

    /// <summary>Main toolbar, inside the rounded group next to the project selection.</summary>
    public const string MainToolBar = "MainWindow_RoundToolBarExtension";

    /// <summary>Main toolbar, after the rounded group.</summary>
    public const string MainToolBarLeft = "MainWindow_LeftToolBarExtension";

    /// <summary>Main toolbar, icons on the right side.</summary>
    public const string MainToolBarRight = "MainWindow_RightToolBarExtension";

    /// <summary>Right side of the status bar.</summary>
    public const string StatusBarRight = "MainWindow_BottomRightExtension";

    /// <summary>Above the text editor. The context is the full path of the file.</summary>
    public const string EditorTop = "EditView_Top";

    /// <summary>Below the text editor. The context is the full path of the file.</summary>
    public const string EditorBottom = "EditView_Bottom";

    /// <summary>Welcome page, below the application name. Meant for short, subtle hints.</summary>
    public const string WelcomeHeader = "WelcomeScreen_Header";
}
