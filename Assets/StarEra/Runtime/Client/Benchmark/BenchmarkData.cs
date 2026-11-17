using System;

namespace StarEra.Client.Benchmark
{
    public sealed class RawBuffer<T> where T : struct
    {
        public readonly T[] Items;
        public int Count { get; private set; }
        public bool Overflow { get; private set; }

        public RawBuffer(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            Items = new T[capacity];
        }

        public bool TryAdd(T value)
        {
            if (Count == Items.Length)
            {
                Overflow = true;
                return false;
            }
            Items[Count++] = value;
            return true;
        }

        public T Get(int index)
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
            return Items[index];
        }
    }
}
