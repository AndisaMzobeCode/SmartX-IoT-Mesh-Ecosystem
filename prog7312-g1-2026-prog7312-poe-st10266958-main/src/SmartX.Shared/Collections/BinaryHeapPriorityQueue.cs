using System.Diagnostics.CodeAnalysis;

namespace SmartX.Shared.Collections;

// priority queue built on a binary min-heap stored in a List.
// LOWER number = served FIRST (0 is the most urgent).
// the heap is only ordered by priority, so to keep equal priorities in
// first-come-first-served order every item also gets an insertion number
// that is used as the tie breaker
public class BinaryHeapPriorityQueue<T>
{
    private readonly List<Entry> _heap = new();
    private long _counter;

    private readonly record struct Entry(T Item, int Priority, long Order);

    public int Count => _heap.Count;

    public void Enqueue(T item, int priority)
    {
        _heap.Add(new Entry(item, priority, _counter++));
        SiftUp(_heap.Count - 1);
    }

    public bool TryDequeue([MaybeNullWhen(false)] out T item)
    {
        if (_heap.Count == 0)
        {
            item = default;
            return false;
        }

        item = _heap[0].Item;

        var lastIndex = _heap.Count - 1;
        _heap[0] = _heap[lastIndex];
        _heap.RemoveAt(lastIndex);

        if (_heap.Count > 0) SiftDown(0);
        return true;
    }

    public bool TryPeek([MaybeNullWhen(false)] out T item)
    {
        if (_heap.Count == 0)
        {
            item = default;
            return false;
        }

        item = _heap[0].Item;
        return true;
    }

    // everything in the order it WOULD come out, without touching the real queue
    public List<T> ToOrderedList()
    {
        var copy = new BinaryHeapPriorityQueue<T>();
        copy._heap.AddRange(_heap);
        copy._counter = _counter;

        var result = new List<T>(copy.Count);
        while (copy.TryDequeue(out var next)) result.Add(next);
        return result;
    }

    private static bool Before(Entry a, Entry b)
        => a.Priority < b.Priority || (a.Priority == b.Priority && a.Order < b.Order);

    private void SiftUp(int index)
    {
        while (index > 0)
        {
            var parent = (index - 1) / 2;
            if (!Before(_heap[index], _heap[parent])) break;
            (_heap[index], _heap[parent]) = (_heap[parent], _heap[index]);
            index = parent;
        }
    }

    private void SiftDown(int index)
    {
        while (true)
        {
            var left = index * 2 + 1;
            var right = left + 1;
            var smallest = index;

            if (left < _heap.Count && Before(_heap[left], _heap[smallest])) smallest = left;
            if (right < _heap.Count && Before(_heap[right], _heap[smallest])) smallest = right;
            if (smallest == index) break;

            (_heap[index], _heap[smallest]) = (_heap[smallest], _heap[index]);
            index = smallest;
        }
    }
}
