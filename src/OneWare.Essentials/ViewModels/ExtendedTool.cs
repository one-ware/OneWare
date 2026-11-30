using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Dock.Controls.DeferredContentControl;
using Dock.Model.Mvvm.Controls;
using OneWare.Essentials.Models;

namespace OneWare.Essentials.ViewModels;

public abstract class ExtendedTool : Tool, IExtendedTool, IDeferredContentPresentation
{
    private object? _headerContent;
    private IImage? _icon;

    protected ExtendedTool(string iconKey)
    {
        Application.Current?.GetResourceObservable(iconKey).Subscribe(x => { Icon = x as IImage; });
        KeepPinnedDockableVisible = true;
    }

    protected ExtendedTool(IImage icon)
    {
        _icon = icon;
    }

    public IImage? Icon
    {
        get => _icon;
        private set => SetProperty(ref _icon, value);
    }

    /// <summary>
    ///     Optional content shown in the tool header instead of the plain title, e.g. a mode switch.
    ///     A control is shown as is (set its DataContext explicitly); any other object is resolved through DataTemplates.
    ///     The content gets the remaining header width left of the header buttons and is clipped.
    /// </summary>
    public object? HeaderContent
    {
        get => _headerContent;
        set => SetProperty(ref _headerContent, value);
    }


    public virtual void InitializeContent()
    {
    }

    public bool DeferContentPresentation => false;
}