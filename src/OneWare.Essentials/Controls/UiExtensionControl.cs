using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using OneWare.Essentials.Models;

namespace OneWare.Essentials.Controls;

public class UiExtensionControl : ContentControl
{
    public static readonly StyledProperty<object?> ContextProperty =
        AvaloniaProperty.Register<UiExtensionControl, object?>(nameof(Context));

    public static readonly StyledProperty<OneWareUiExtension?> UiExtensionProperty =
        AvaloniaProperty.Register<UiExtensionControl, OneWareUiExtension?>(nameof(UiExtension));

    private bool _isContentPending;

    public object? Context
    {
        get => GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public OneWareUiExtension? UiExtension
    {
        get => GetValue(UiExtensionProperty);
        set => SetValue(UiExtensionProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ContentControl);


    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == UiExtensionProperty) ConstructContent();

        if (change.Property == ContextProperty) ConstructContent();
    }

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);

        if (_isContentPending) ConstructContent();
    }

    private void ConstructContent()
    {
        // Bindings can already set the extension while this control gets its parent. A view created then is styled
        // without its ancestors, and styles like "Border.statusbar Button" would never apply to it.
        _isContentPending = Parent == null;
        if (_isContentPending) return;

        if (UiExtension == null)
        {
            Content = null;
            return;
        }
        
        var extension = UiExtension.CreateUiExtension(Context);
        if (extension != null) Content = extension;
    }
}