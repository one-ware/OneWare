using Avalonia.Input;
using Avalonia.Interactivity;
using OneWare.Output.Views;
using OneWare.SerialMonitor.ViewModels;

namespace OneWare.SerialMonitor.Views;

public partial class SerialMonitorView : OutputBaseView
{
    public SerialMonitorView()
    {
        InitializeComponent();

        CommandBox.AddHandler(KeyDownEvent, (sender, args) =>
        {
            if (DataContext is SerialMonitorBaseViewModel vm)
            {
                if (args.Key == Key.Up) vm.InsertUp();
                else if (args.Key == Key.Down) vm.InsertDown();
                else return;

                CommandBox.CaretIndex = CommandBox.Text?.Length ?? 0;
                args.Handled = true;
            }
            // Before the text box, which uses the arrow keys itself
        }, RoutingStrategies.Tunnel);

        FindButton.Click += (_, _) =>
        {
            if (Output.SearchPanel is not { } searchPanel) return;
            var selection = Output.SelectedText;
            if (selection.Length > 0 && !selection.Contains('\n'))
                searchPanel.SearchPattern = selection;
            searchPanel.Open();
            searchPanel.Reactivate();
        };
    }
}