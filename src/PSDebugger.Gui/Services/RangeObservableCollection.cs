using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace PSDebugger.Gui.Services;

/// <summary>
/// ObservableCollection that can drop items from the front and append many items with a single
/// change notification. Adding thousands of output lines one by one would make the list (and its
/// filtered view) update thousands of times and freeze the window.
/// </summary>
public sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    /// <summary>Removes the first <paramref name="removeFromStart"/> items, appends <paramref name="add"/>, then raises one Reset.</summary>
    public void ReplaceRange(int removeFromStart, IReadOnlyList<T> add)
    {
        if (removeFromStart <= 0 && add.Count == 0) return;
        CheckReentrancy();
        var list = (List<T>)Items;
        if (removeFromStart > 0) list.RemoveRange(0, Math.Min(removeFromStart, list.Count));
        list.AddRange(add);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
