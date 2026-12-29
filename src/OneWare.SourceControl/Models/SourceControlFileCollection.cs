using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace OneWare.SourceControl.Models;

/// <summary>
///     A sorted list of changed files that can be refreshed in linear time. Repositories can have tens of thousands of
///     changes and are refreshed often, so an unchanged file must not cost more than one comparison on the UI thread.
/// </summary>
public class SourceControlFileCollection : ObservableCollection<SourceControlFileModel>
{
    /// <summary>
    ///     Above this many added or removed files a single reset is used. In a list with thousands of files, every
    ///     single insert costs the ListBox about as much as a complete reset, which also keeps the selection.
    /// </summary>
    private const int MaxIncrementalChanges = 3;

    public static IComparer<SourceControlFileModel> Order { get; } =
        Comparer<SourceControlFileModel>.Create((a, b) =>
        {
            var byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : string.CompareOrdinal(a.Status.FilePath, b.Status.FilePath);
        });

    /// <summary>
    ///     Makes the collection match <paramref name="files" />, keeping the instances of files that are already listed.
    /// </summary>
    /// <param name="files">The new content, sorted by <see cref="Order" />.</param>
    /// <param name="onAdding">Called for each file that was not listed before.</param>
    public void Update(IReadOnlyList<SourceControlFileModel> files, Action<SourceControlFileModel>? onAdding = null)
    {
        var merged = new List<SourceControlFileModel>(files.Count);
        var kept = 0;
        var existing = 0;

        foreach (var file in files)
        {
            var order = 1;
            while (existing < Count && (order = Order.Compare(this[existing], file)) < 0) existing++;

            if (existing < Count && order == 0)
            {
                var current = this[existing++];
                current.Status = file.Status;
                merged.Add(current);
                kept++;
            }
            else
            {
                onAdding?.Invoke(file);
                merged.Add(file);
            }
        }

        var changes = Count - kept + (merged.Count - kept);
        if (changes == 0) return;

        if (changes > MaxIncrementalChanges)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (var file in merged) Items.Add(file);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
            return;
        }

        for (var i = 0; i < merged.Count; i++)
        {
            while (i < Count && !ReferenceEquals(this[i], merged[i]) && Order.Compare(this[i], merged[i]) < 0)
                RemoveAt(i);
            if (i >= Count || !ReferenceEquals(this[i], merged[i])) Insert(i, merged[i]);
        }

        while (Count > merged.Count) RemoveAt(Count - 1);
    }
}
