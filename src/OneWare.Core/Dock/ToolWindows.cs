using Dock.Model.Controls;
using Dock.Model.Core;

namespace OneWare.Core.Dock;

public enum ToolWindowSide
{
    Left,
    Right,
    Bottom
}

/// <param name="Dockable">The tool.</param>
/// <param name="Side">Window edge the tool belongs to.</param>
/// <param name="IsOpen">True if the content of the tool is visible.</param>
/// <param name="IsFocused">True if the tool is open and was used last.</param>
public record ToolWindowState(IDockable Dockable, ToolWindowSide Side, bool IsOpen, bool IsFocused);

/// <summary>
///     Reads the tool windows of a dock layout and collapses their docks.
/// </summary>
/// <remarks>
///     A dock is collapsed by flagging it as empty although it still has tools. Dock then gives its space to the
///     neighbours and restores the previous size later, and the structure of the layout stays the way the user made it.
///     Dock itself resets the flag when tools are added or removed.
/// </remarks>
public static class ToolWindows
{
    /// <summary>
    ///     Lists the tools in the main window. Tools in floating windows are not included.
    /// </summary>
    public static IEnumerable<ToolWindowState> Get(IRootDock? layout)
    {
        if (layout == null) yield break;

        foreach (var dock in GetToolDocks(layout))
        foreach (var tool in dock.VisibleDockables ?? [])
        {
            var isOpen = !dock.IsEmpty && dock.ActiveDockable == tool;
            yield return new ToolWindowState(tool, GetSide(dock.Alignment), isOpen, isOpen && dock.IsActive);
        }

        foreach (var (tools, side) in new[]
                 {
                     (layout.LeftPinnedDockables, ToolWindowSide.Left),
                     (layout.TopPinnedDockables, ToolWindowSide.Left),
                     (layout.RightPinnedDockables, ToolWindowSide.Right),
                     (layout.BottomPinnedDockables, ToolWindowSide.Bottom)
                 })
        foreach (var tool in tools ?? [])
        {
            var isOpen = layout.PinnedDock?.VisibleDockables?.Contains(tool) ?? false;
            yield return new ToolWindowState(tool, side, isOpen, isOpen && layout.PinnedDock!.IsActive);
        }
    }

    public static IEnumerable<IToolDock> GetToolDocks(IDockable? dockable)
    {
        if (dockable is not IDock { VisibleDockables: { } children } dock) yield break;
        if (dock is IToolDock toolDock) yield return toolDock;

        foreach (var child in children)
        foreach (var result in GetToolDocks(child))
            yield return result;
    }

    public static bool IsCollapsed(IToolDock dock)
    {
        return dock is { IsEmpty: true, VisibleDockables.Count: > 0 };
    }

    public static void SetCollapsed(IToolDock dock, bool collapsed)
    {
        if (dock.VisibleDockables is not { Count: > 0 } || !dock.IsCollapsable) return;

        dock.IsEmpty = collapsed;

        // A row or column without visible content has to collapse too, and to come back with its first visible child
        for (var parent = dock.Owner as IDock; parent is { IsCollapsable: true }; parent = parent.Owner as IDock)
            parent.IsEmpty = parent.VisibleDockables?.All(IsWithoutContent) ?? true;
    }

    private static bool IsWithoutContent(IDockable dockable)
    {
        return dockable is ISplitter or IDock { IsEmpty: true, IsCollapsable: true };
    }

    private static ToolWindowSide GetSide(Alignment alignment)
    {
        return alignment switch
        {
            Alignment.Right => ToolWindowSide.Right,
            Alignment.Bottom => ToolWindowSide.Bottom,
            _ => ToolWindowSide.Left
        };
    }
}
