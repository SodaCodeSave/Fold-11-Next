using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Fold11Next.Collections;

/// <summary>
/// 支持批量增删的 ObservableCollection，整批变更只发出一次 Reset 通知。
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        Items.Clear();
        foreach (var item in items) Items.Add(item);
        RaiseReset();
    }

    public void AppendRange(IEnumerable<T> items) => InsertRange(Count, items);

    public void InsertRange(int index, IEnumerable<T> items)
    {
        var list = items as IList<T> ?? items.ToList();
        if (list.Count == 0) return;
        for (int i = 0; i < list.Count; i++)
            Items.Insert(index + i, list[i]);
        RaiseReset();
    }

    public void RemoveWhere(Predicate<T> match)
    {
        bool removed = false;
        for (int i = Count - 1; i >= 0; i--)
        {
            if (!match(this[i])) continue;
            Items.RemoveAt(i);
            removed = true;
        }
        if (removed) RaiseReset();
    }

    private void RaiseReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
