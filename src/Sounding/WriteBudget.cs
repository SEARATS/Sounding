using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace Sounding
{
    // Charge logical application bytes immediately before writing. All background
    // publishers share these allowances, including bytes spent on failed attempts.
    internal static class WriteBudget
    {
        internal enum Traffic { State, Control, Checkpoint, Final }

        private static readonly Pacer Shared = new Pacer(Stopwatch.GetTimestamp, Stopwatch.Frequency, Thread.Sleep);

        internal static void Charge(int bytes) => Shared.Charge(bytes, Traffic.Control);
        internal static void ChargeState(int bytes) => Shared.Charge(bytes, Traffic.State);
        internal static Stream Wrap(Stream output) => new Output(Shared, output, Traffic.Final, null);
        internal static Output Final(Stream output, SHA256? hash) => new Output(Shared, output, Traffic.Final, hash);
        // The containing archive is already paced, including headers and its central directory.
        internal static Output ZipEntry(Stream entry, SHA256? hash) => new Output(null, entry, Traffic.Final, hash);
        internal static long FinalBytes => Interlocked.Read(ref Shared.Bytes[(int)Traffic.Final]);
        internal static Output Checkpoint(Stream output, SHA256? hash) => new Output(Shared, output, Traffic.Checkpoint, hash);

        internal sealed class Pacer
        {
            // The token bucket bounds every interval by burst + rate * duration.
            // In decimal MB the combined bounds are 4.95 in 1 s and 29.7 in 10 s.
            // Control and checkpoints together get at most 2.9 MB per 30 s.
            private const int Burst = 2_200_000, Rate = 2_750_000;
            private const int NormalBurst = 1_100_000, NormalRate = 60_000;
            private readonly object gate = new object();
            private readonly Func<long> ticks;
            private readonly long frequency;
            private readonly Action<int> sleep;
            // Per-traffic totals include retries. Sample these off the game thread for
            // aggregate I/O verification without adding a file or a per-write log.
            internal readonly long[] Bytes = new long[4];
            internal readonly long[] Operations = new long[4];
            private long last;
            private double available = Burst, normal = NormalBurst;

            internal Pacer(Func<long> ticks, long frequency, Action<int> sleep)
            {
                this.ticks = ticks;
                this.frequency = frequency;
                this.sleep = sleep;
                last = ticks();
            }

            internal void Charge(int bytes, Traffic traffic)
            {
                if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
                if (bytes == 0) return;
                bool state = traffic == Traffic.State;
                bool recording = traffic == Traffic.Control || traffic == Traffic.Checkpoint;
                // Leave room for synchronous numbering and for control while a snapshot is writing.
                int required = checked(bytes + (state ? 0 : 64_000));
                int ordinary = checked(bytes + (traffic == Traffic.Checkpoint ? 100_000 : 0));
                if (required > Burst || recording && ordinary > NormalBurst)
                    throw new IOException("Split oversized writes before charging the write budget.");

                while (true)
                {
                    int delay;
                    lock (gate)
                    {
                        long now = ticks();
                        double elapsed = (now - last) / (double)frequency;
                        available = Math.Min(Burst, available + elapsed * Rate);
                        normal = Math.Min(NormalBurst, normal + elapsed * NormalRate);
                        last = now;
                        double wait = (required - available) / Rate;
                        if (recording) wait = Math.Max(wait, (ordinary - normal) / NormalRate);
                        if (wait <= 0)
                        {
                            Bytes[(int)traffic] += bytes;
                            Operations[(int)traffic]++;
                            available -= bytes;
                            if (recording) normal -= bytes;
                            return;
                        }
                        // Allocation is synchronous on first Arm. Never sleep on the game thread.
                        if (state) throw new IOException("Numbering write budget exhausted. Retry shortly.");
                        delay = Math.Max(1, (int)Math.Ceiling(wait * 1000));
                    }
                    sleep(delay);
                }
            }
        }

        // Writers own the underlying stream and close it themselves so close failures
        // can be reported alongside serialization errors. Limit the size of each charge.
        internal sealed class Output : Stream
        {
            private const int Chunk = 64 * 1024;
            private readonly Pacer? pacer;
            private readonly Stream output;
            private readonly Traffic traffic;
            private readonly SHA256? hash;
            internal long Written { get; private set; }

            internal Output(Pacer? pacer, Stream output, Traffic traffic, SHA256? hash)
            {
                this.pacer = pacer;
                this.output = output;
                this.traffic = traffic;
                this.hash = hash;
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                _ = buffer.AsSpan(offset, count);
                while (count > 0)
                {
                    int size = Math.Min(count, Chunk);
                    hash?.TransformBlock(buffer, offset, size, buffer, offset);
                    pacer?.Charge(size, traffic);
                    output.Write(buffer.AsSpan(offset, size));
                    Written += size;
                    offset += size;
                    count -= size;
                }
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                while (!buffer.IsEmpty)
                {
                    int size = Math.Min(buffer.Length, Chunk);
                    var chunk = buffer.Slice(0, size);
                    if (hash == null)
                    {
                        pacer?.Charge(size, traffic);
                        output.Write(chunk);
                        Written += size;
                    }
                    else base.Write(chunk); // HashAlgorithm consumes byte arrays. Bound the temporary copy.
                    buffer = buffer.Slice(size);
                }
            }

            public override void Flush() => output.Flush();
            public override bool CanWrite => output.CanWrite;
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}
