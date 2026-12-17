// Sounding · Bounded history storage
//
// Purpose
//   Expose chronological indexing over fixed-capacity observation buffers.
// Responsibilities
//   Track overwritten entries separately from deliberate trimming and support in-place bucket updates.

using System;

namespace Sounding
{
    internal interface IHistoryView<T> where T : struct
    {
        int Count { get; }
        long Overwritten { get; }
        T this[int index] { get; }
    }

    // Single-writer storage, indexed from oldest to newest even after wrapping.
    internal sealed class HistoryRing<T> : IHistoryView<T> where T : struct
    {
        private readonly T[] items;
        private int first;

        /// <summary>Allocates fixed storage and carries forward any recorded overwrite count.</summary>
        internal HistoryRing(int capacity, long overwritten = 0)
        {
            items = new T[capacity];
            Overwritten = overwritten;
        }

        public int Count { get; private set; }
        internal bool Full => Count == items.Length;
        public long Overwritten { get; private set; }

        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count)
                    throw new ArgumentOutOfRangeException(nameof(index));
                return items[Slot(index)];
            }
        }

        /// <summary>Appends at the newest end and returns its storage until that slot is reused.</summary>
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

        /// <summary>Trims a retained prefix without charging it to capacity loss.</summary>
        internal void DiscardOldest(int count)
        {
            if ((uint)count > (uint)Count)
                throw new ArgumentOutOfRangeException(nameof(count));
            first = Slot(count);
            Count -= count;
        }

        /// <summary>Maps a logical position through at most one wrap, including the next append slot.</summary>
        private int Slot(int index)
        {
            int position = first + index;
            return position < items.Length ? position : position - items.Length;
        }
    }
}
