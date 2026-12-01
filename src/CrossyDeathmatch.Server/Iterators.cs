using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Server;

public interface IIterator
{
    bool HasNext();
    string Next();
}

public class ListIterator(List<string> items) : IIterator
{
    private readonly List<string> _items = items;
    private int _index;
    public bool HasNext() => _index < _items.Count;
    public string Next() => _items[_index++];
}

public class DictionaryIterator(Dictionary<string, int> counts) : IIterator
{
    private readonly Dictionary<string, int> _counts = counts;
    private readonly List<string> _keys = counts.Keys.ToList();
    private int _index;
    public bool HasNext() => _index < _keys.Count;
    public string Next()
    {
        var key = _keys[_index++];
        return $"{key}: {_counts[key]}";
    }
}

public class ArrayIterator(int[] counts) : IIterator
{
    private readonly int[] _counts = counts;
    private int _index;
    public bool HasNext() => _index < _counts.Length;
    public string Next()
    {
        var lane = (LaneType)_index;
        return $"{lane}: {_counts[_index++]}";
    }
}
