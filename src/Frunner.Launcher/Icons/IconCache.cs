namespace Frunner.Launcher.Icons;

/// <summary>
/// Sınırlı LRU önbellek; aynı anahtar için tek yükleme (hızlı yazarken aynı ikon için yarış yok). Başarısız yükleme
/// null döndürür ve o da önbellekte kalır: okunamayan hedef her çizimde yeniden denenmez.
/// </summary>
public sealed class IconCache<T>(int capacity) where T : class
{
    readonly Lock _gate = new();
    readonly Dictionary<string, LinkedListNode<(string Key, Task<T?> Value)>> _map = new(StringComparer.Ordinal);
    readonly LinkedList<(string Key, Task<T?> Value)> _order = new();

    public int Count { get { lock (_gate) return _map.Count; } }

    public bool TryGet(string key, out T? value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node) && node.Value.Value.IsCompletedSuccessfully)
            {
                Touch(node);
                value = node.Value.Value.Result;
                return true;
            }
        }
        value = null;
        return false;
    }

    public Task<T?> GetOrLoadAsync(string key, Func<Task<T?>> load)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                Touch(node);
                return node.Value.Value;
            }
            var task = load(); // yükleyici yalnızca kuyruğa ekler; kilit altında beklemez
            _map[key] = _order.AddFirst((key, task));
            while (_map.Count > capacity)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
            }
            return task;
        }
    }

    void Touch(LinkedListNode<(string Key, Task<T?> Value)> node)
    {
        _order.Remove(node);
        _order.AddFirst(node);
    }
}
