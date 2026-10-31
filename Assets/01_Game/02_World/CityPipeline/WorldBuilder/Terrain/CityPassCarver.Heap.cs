using System;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>A* priority queue for the city-pass corridor search.</summary>
    public static partial class CityPassCarver
    {
        /// <summary>Deterministic min-heap over node ids with float priorities.</summary>
        private sealed class BinaryHeap
        {
            private int[] _ids;
            private float[] _keys;
            private int _count;

            public BinaryHeap(int capacity)
            {
                _ids = new int[Mathf.Max(16, capacity)];
                _keys = new float[_ids.Length];
            }

            public int Count => _count;

            public void Push(int id, float key)
            {
                if (_count == _ids.Length)
                {
                    Array.Resize(ref _ids, _ids.Length * 2);
                    Array.Resize(ref _keys, _keys.Length * 2);
                }

                var i = _count++;
                _ids[i] = id;
                _keys[i] = key;
                while (i > 0)
                {
                    var parent = (i - 1) / 2;
                    if (_keys[parent] <= _keys[i])
                        break;
                    Swap(parent, i);
                    i = parent;
                }
            }

            public int Pop()
            {
                var top = _ids[0];
                _count--;
                if (_count > 0)
                {
                    _ids[0] = _ids[_count];
                    _keys[0] = _keys[_count];
                    SiftDown(0);
                }

                return top;
            }

            private void SiftDown(int i)
            {
                while (true)
                {
                    var left = i * 2 + 1;
                    if (left >= _count)
                        return;
                    var right = left + 1;
                    var smallest = right < _count && _keys[right] < _keys[left] ? right : left;
                    if (_keys[i] <= _keys[smallest])
                        return;
                    Swap(i, smallest);
                    i = smallest;
                }
            }

            private void Swap(int a, int b)
            {
                var id = _ids[a];
                _ids[a] = _ids[b];
                _ids[b] = id;
                var key = _keys[a];
                _keys[a] = _keys[b];
                _keys[b] = key;
            }
        }
    }
}
