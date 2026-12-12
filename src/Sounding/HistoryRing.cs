using System;

namespace Sounding
{
    // Single-writer storage, indexed from oldest to newest even after wrapping.
    internal sealed class HistoryRing<T> where T : struct
    {
        private readonly T[] items;
        private int first;

        internal HistoryRing(int capacity) => items = new T[capacity];

        internal int Count { get; private set; }
        internal bool Full => Count == items.Length;
        internal long Overwritten { get; private set; }

        internal T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count)
                    throw new ArgumentOutOfRangeException(nameof(index));
                return items[Slot(index)];
            }
        }

        internal ref T Append(T value)
        {
            int slot = Slot(Count);
            if (Full)
            {
                first = Slot(1);
                Overwritten++;
            }
            else
                Count++;
            items[slot] = value;
            return ref items[slot];
        }

        internal ref T Newest => ref items[Slot(Count - 1)];

        internal void DiscardOldest(int count)
        {
            if ((uint)count > (uint)Count)
                throw new ArgumentOutOfRangeException(nameof(count));
            first = Slot(count);
            Count -= count;
        }

        private int Slot(int index)
        {
            int position = first + index;
            return position < items.Length ? position : position - items.Length;
        }
    }
}
