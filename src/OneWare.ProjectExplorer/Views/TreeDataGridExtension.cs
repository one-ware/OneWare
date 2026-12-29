using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Models.TreeDataGrid;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using OneWare.Essentials.Models;

namespace OneWare.ProjectExplorer.Views;

/// <summary>
///     Expands and collapses the rows of a <see cref="TreeDataGrid" /> with <see cref="IProjectExplorerNode.IsExpanded" />
///     of their entries. A binding in a style does not work for this, because it can stay inactive on recycled cells.
///     The other direction is handled by the view model with the events of the source.
/// </summary>
public abstract class TreeDataGridExtension : AvaloniaObject
{
    public static readonly AttachedProperty<bool> SyncIsExpandedProperty =
        AvaloniaProperty.RegisterAttached<TreeDataGridExtension, TreeDataGrid, bool>("SyncIsExpanded");

    private static readonly AttachedProperty<RowSync?> RowSyncProperty =
        AvaloniaProperty.RegisterAttached<TreeDataGridExtension, TreeDataGridRow, RowSync?>("RowSync");

    static TreeDataGridExtension()
    {
        SyncIsExpandedProperty.Changed.AddClassHandler<TreeDataGrid>((tree, args) =>
        {
            tree.RowPrepared -= OnRowPrepared;
            tree.RowClearing -= OnRowClearing;
            if (!args.GetNewValue<bool>()) return;
            tree.RowPrepared += OnRowPrepared;
            tree.RowClearing += OnRowClearing;
        });
    }

    public static bool GetSyncIsExpanded(TreeDataGrid tree)
    {
        return tree.GetValue(SyncIsExpandedProperty);
    }

    public static void SetSyncIsExpanded(TreeDataGrid tree, bool value)
    {
        tree.SetValue(SyncIsExpandedProperty, value);
    }

    private static void OnRowPrepared(object? sender, TreeDataGridRowEventArgs e)
    {
        e.Row.GetValue(RowSyncProperty)?.Dispose();
        e.Row.SetValue(RowSyncProperty, e.Row.Model is IProjectExplorerNode node ? new RowSync(e.Row, node) : null);
    }

    private static void OnRowClearing(object? sender, TreeDataGridRowEventArgs e)
    {
        e.Row.GetValue(RowSyncProperty)?.Dispose();
        e.Row.SetValue(RowSyncProperty, null);
    }

    private sealed class RowSync : IDisposable
    {
        private readonly IProjectExplorerNode _node;
        private readonly TreeDataGridRow _row;

        public RowSync(TreeDataGridRow row, IProjectExplorerNode node)
        {
            _row = row;
            _node = node;
            _node.PropertyChanged += OnPropertyChanged;

            // Rows are prepared while the tree is measured, it can't change its rows then
            if (FindExpander() is { } expander && expander.IsExpanded != _node.IsExpanded)
                Dispatcher.UIThread.Post(Apply);
        }

        public void Dispose()
        {
            _node.PropertyChanged -= OnPropertyChanged;
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IProjectExplorerNode.IsExpanded)) Apply();
        }

        private void Apply()
        {
            if (FindExpander() is { } expander && expander.IsExpanded != _node.IsExpanded)
                expander.IsExpanded = _node.IsExpanded;
        }

        private IExpander? FindExpander()
        {
            // The row may show another entry by now
            if (_row.RowIndex < 0 || _row.Rows is not { } rows || _row.RowIndex >= rows.Count) return null;
            return rows[_row.RowIndex] is { } row && ReferenceEquals(row.Model, _node) ? row as IExpander : null;
        }
    }
}
