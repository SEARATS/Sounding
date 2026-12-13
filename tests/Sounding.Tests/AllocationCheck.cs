// Offline fixtures only. A background collection started by earlier large buffers
// can change the thread's allocation counter during an otherwise empty loop.
internal static class AllocationCheck
{
    internal static long Begin()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        return GC.GetAllocatedBytesForCurrentThread();
    }
}
