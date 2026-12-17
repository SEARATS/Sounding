// Sounding · Offline allocation measurements
//
// Purpose
//   Keep earlier large buffers from distorting a later fixture’s allocation count.
// Responsibilities
//   Finish a blocking collection before measuring the current thread. A collection
//   during an otherwise empty loop can change the observed count.

internal static class AllocationCheck
{
    /// <summary>Returns the byte count to subtract from a later reading on the same thread.</summary>
    internal static long Begin()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        return GC.GetAllocatedBytesForCurrentThread();
    }
}
