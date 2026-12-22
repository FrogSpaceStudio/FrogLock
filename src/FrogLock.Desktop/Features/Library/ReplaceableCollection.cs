using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace FrogLock.Desktop.Features.Library;

public sealed class ReplaceableCollection<T> : ObservableCollection<T>
{
    public event Action? Rearranging;

    public event Action? Rearranged;

    public void ReplaceAll(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();
        Rearranging?.Invoke();
        if (OnlyMove(items) is var (from, to))
        {
            Move(from, to);
        }
        else
        {
            Reset(items);
        }

        Rearranged?.Invoke();
    }

    private (int From, int To)? OnlyMove(IReadOnlyList<T> items)
    {
        if (items.Count != Count)
        {
            return null;
        }

        var same = EqualityComparer<T>.Default;
        var first = 0;
        while (first < Count && same.Equals(Items[first], items[first]))
        {
            first++;
        }

        var last = Count - 1;
        while (last > first && same.Equals(Items[last], items[last]))
        {
            last--;
        }

        if (first >= last)
        {
            return null;
        }

        var between = last - first;
        return same.Equals(Items[first], items[last]) && Enumerable.Range(first, between).All(index => same.Equals(Items[index + 1], items[index])) ? (first, last)
            : same.Equals(Items[last], items[first]) && Enumerable.Range(first, between).All(index => same.Equals(Items[index], items[index + 1])) ? (last, first)
            : null;
    }

    private void Reset(IReadOnlyList<T> items)
    {
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
