using System.Collections.Generic;
using HydroLibra.Simulation;

namespace HydroLibra.Services
{
    /// <summary>
    ///     线程安全的 LRU 模拟结果缓存, 容量 8.
    /// </summary>
    public sealed class SimulationCache
    {
        private readonly int capacity;
        private readonly object gate = new object();
        private readonly Dictionary<string, LinkedListNode<Entry>> map = new Dictionary<string, LinkedListNode<Entry>>();
        private readonly LinkedList<Entry> list = new LinkedList<Entry>();

        /// <summary>
        ///     构造缓存.
        /// </summary>
        /// <param name="capacity">
        ///     容量上限.
        /// </param>
        public SimulationCache(int capacity = 8)
        {
            this.capacity = capacity;
        }

        /// <summary>
        ///     尝试获取缓存结果并刷新最近使用顺序.
        /// </summary>
        /// <param name="key">
        ///     缓存键.
        /// </param>
        /// <param name="result">
        ///     缓存结果.
        /// </param>
        /// <returns>
        ///     是否命中.
        /// </returns>
        public bool TryGet(string key, out SimulationResult? result)
        {
            lock (gate)
            {
                if (map.TryGetValue(key, out LinkedListNode<Entry>? node))
                {
                    list.Remove(node);
                    list.AddFirst(node);
                    result = node.Value.Result;
                    return true;
                }
            }

            result = null;
            return false;
        }

        /// <summary>
        ///     写入缓存并淘汰最久未使用项.
        /// </summary>
        /// <param name="key">
        ///     缓存键.
        /// </param>
        /// <param name="result">
        ///     不可变模拟结果.
        /// </param>
        public void Add(string key, SimulationResult result)
        {
            lock (gate)
            {
                if (map.TryGetValue(key, out LinkedListNode<Entry>? existing))
                {
                    list.Remove(existing);
                    map.Remove(key);
                }

                Entry entry = new Entry(key, result);
                LinkedListNode<Entry> node = new LinkedListNode<Entry>(entry);
                list.AddFirst(node);
                map[key] = node;
                while (map.Count > capacity && list.Last != null)
                {
                    LinkedListNode<Entry> last = list.Last;
                    list.RemoveLast();
                    map.Remove(last.Value.Key);
                }
            }
        }

        /// <summary>
        ///     清空缓存.
        /// </summary>
        public void Clear()
        {
            lock (gate)
            {
                map.Clear();
                list.Clear();
            }
        }

        private readonly struct Entry
        {
            internal Entry(string key, SimulationResult result)
            {
                Key = key;
                Result = result;
            }

            internal string Key { get; }

            internal SimulationResult Result { get; }
        }
    }
}
