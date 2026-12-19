using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace ForeverExiled.App.ViewModels;

/// <summary>Replaces a list's contents with one Reset notification instead of one event per item.</summary>
public sealed class ResettableObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var replacement = items.ToArray();
        if (Count == replacement.Length && this.SequenceEqual(replacement)) return;

        CheckReentrancy();
        Items.Clear();
        foreach (var item in replacement)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
