namespace OneWare.Essentials.Services;

/// <summary>
///     Paths of the main menu for <see cref="IWindowService.RegisterMenuItem" />.
///     Append <c>/PartId</c> to add items to a submenu that has no constant here.
/// </summary>
public static class MenuPaths
{
    public const string Main = "MainWindow_MainMenu";
    public const string File = Main + "/File";
    public const string FileNew = File + "/New";
    public const string FileOpen = File + "/Open";
    public const string View = Main + "/View";
    public const string ToolWindows = View + "/Tool Windows";
    public const string Code = Main + "/Code";
    public const string Build = Main + "/Build";
    public const string Extras = Main + "/Extras";
    public const string Help = Main + "/Help";
}
