using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.LogicalTree;
using OneWare.Essentials.Controls;

namespace OneWare.Core.Views.Windows;

/// <summary>
///     Shows the command manager inside a window instead of in a window of its own, so the content behind it can be
///     blurred. Closes when the view closes or on a click next to it.
/// </summary>
public class CommandManagerPopup : Popup
{
    private const double TopOffset = 120;

    protected override Type StyleKeyOverride => typeof(Popup);

    public static void Show(Window owner, FlexibleWindow view)
    {
        var popup = new CommandManagerPopup
        {
            ShouldUseOverlayLayer = true,
            PlacementTarget = owner,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.Top,
            PlacementGravity = PopupGravity.Bottom,
            VerticalOffset = TopOffset,
            Child = new Border
            {
                Classes = { "overlay", "glass-frame", "command-palette" },
                Width = view.PrefWidth,
                Child = new Border { Classes = { "glass-surface", "command-palette" }, Child = view }
            }
        };
        // Stays open while the view shows a dialog
        popup.Bind(IsLightDismissEnabledProperty, view.GetObservable(FlexibleWindow.CloseOnDeactivatedProperty));

        view.Closed += (_, _) => popup.IsOpen = false;
        popup.Closed += (_, _) =>
        {
            ((ISetLogicalParent)popup).SetParent(null);
            popup.Child = null;
        };

        // Styles of the owner apply to the popup
        ((ISetLogicalParent)popup).SetParent(owner);
        popup.IsOpen = true;
    }
}
