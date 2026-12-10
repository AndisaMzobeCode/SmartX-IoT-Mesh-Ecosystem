using System.Collections;

namespace SmartX.Shared.Collections;

// fixed-size list basically - once it hits capacity, adding a new item
// drops the oldest one. using this to keep only the last N readings per
// sensor instead of letting the list grow forever
public class RollingWindow<T> : IEnumerable<T>
{
    private readonly List<T> _items;

    public int Capacity { get; }

    public RollingWindow(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
        _items = new List<T>(capacity);
    }

    public void Add(T item)
    {
        _items.Add(item);
        if (_items.Count > Capacity)
        {
            _items.RemoveAt(0); // evict oldest
        }
    }

    public int Count => _items.Count;

    public T this[int index] => _items[index];

    public T? Last => _items.Count > 0 ? _items[^1] : default;

    public IReadOnlyList<T> Snapshot() => _items.AsReadOnly();

    public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
