// Sounding · Shared write budget
//
// Purpose
//   Bound the aggregate bytes that recording storage, control files, and
//   numbering submit to output streams.
// Responsibilities
//   Pace writes by traffic class and stream checksums over original file content.
//   Count application bytes submitted to the stream, including failed attempts.

using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace Sounding
{
    internal static class WriteBudget
    {
        internal enum Traffic { State, Control, Checkpoint, Final }

        // One per capture with checkpoints. A stream already open on the worker
        // must see the cutoff without reading mutable recorder state.
        internal sealed class CheckpointPacing
        {
            internal volatile bool Draining;
        }

        private static readonly Pacer Shared = new Pacer(Stopwatch.GetTimestamp, Stopwatch.Frequency, Thread.Sleep);

        /// <summary>Charges control writes against the shared and normal recording allowances.</summary>
        internal static void Charge(int bytes) => Shared.Charge(bytes, Traffic.Control);
        /// <summary>Charges synchronous numbering writes without waiting for the allowance to refill.</summary>
        internal static void ChargeState(int bytes) => Shared.Charge(bytes, Traffic.State);
        /// <summary>Paces ZIP container output, outcome files, and annotation files as final traffic.</summary>
        internal static Stream Wrap(Stream output) => new Output(Shared, output, Traffic.Final, null);
        /// <summary>Paces directory output and optionally feeds its original bytes into the checksum.</summary>
        internal static Output Final(Stream output, SHA256? hash) => new Output(Shared, output, Traffic.Final, hash);
        /// <summary>Hashes original entry bytes when requested. The archive wrapper charges compressed bytes and ZIP overhead.</summary>
        internal static Output ZipEntry(Stream entry, SHA256? hash) => new Output(null, entry, Traffic.Final, hash);
        internal static long FinalBytes => Interlocked.Read(ref Shared.Bytes[(int)Traffic.Final]);
        /// <summary>Charges checkpoint bytes to their original counter through sampling and drain.</summary>
        internal static Output Checkpoint(Stream output, SHA256? hash, CheckpointPacing? pacing = null) =>
            new Output(Shared, output, Traffic.Checkpoint, hash, pacing);

        internal sealed class Pacer
        {
            // Each token bucket bounds bytes charged in an interval by burst plus rate times duration.
            // In decimal MB the combined bounds are 4.95 in 1 s and 29.7 in 10 s.
            // During sampling, control and checkpoints together get at most 2.9 MB per 30 s.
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

            /// <summary>Starts with both allowances full and uses the supplied monotonic ticks and sleep callback.</summary>
            internal Pacer(Func<long> ticks, long frequency, Action<int> sleep)
            {
                this.ticks = ticks;
                this.frequency = frequency;
                this.sleep = sleep;
                last = ticks();
            }

            /// <summary>Reserves and counts bytes before writing, so a downstream failure keeps the attempted bytes charged.</summary>
            internal void Charge(int bytes, Traffic traffic, CheckpointPacing? pacing = null)
            {
                if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
                if (bytes == 0) return;
                bool state = traffic == Traffic.State;
                bool recording = traffic == Traffic.Control || traffic == Traffic.Checkpoint;
                // These margins are admission checks. Only the submitted bytes are debited.
                // Keep 64,000 bytes free for numbering and 100,000 in the normal allowance
                // for control traffic while a checkpoint is writing.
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
                        // Recheck after a sleep. Once sampling ends, the sealed checkpoint
                        // shares the final export deadline and still spends aggregate credit.
                        bool useNormal = recording && !(traffic == Traffic.Checkpoint && pacing?.Draining == true);
                        if (useNormal) wait = Math.Max(wait, (ordinary - normal) / NormalRate);
                        if (wait <= 0)
                        {
                            Bytes[(int)traffic] += bytes;
                            Operations[(int)traffic]++;
                            available -= bytes;
                            if (useNormal) normal -= bytes;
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
            private readonly CheckpointPacing? pacing;
            private readonly SHA256? hash;
            internal long Written { get; private set; }

            /// <summary>Wraps a caller-owned stream with optional pacing and incremental hashing.</summary>
            internal Output(Pacer? pacer, Stream output, Traffic traffic, SHA256? hash, CheckpointPacing? pacing = null)
            {
                this.pacer = pacer;
                this.output = output;
                this.traffic = traffic;
                this.pacing = pacing;
                this.hash = hash;
            }

            /// <summary>Hashes and charges bounded chunks before writing them to the underlying stream.</summary>
            public override void Write(byte[] buffer, int offset, int count)
            {
                _ = buffer.AsSpan(offset, count);
                while (count > 0)
                {
                    int size = Math.Min(count, Chunk);
                    hash?.TransformBlock(buffer, offset, size, buffer, offset);
                    pacer?.Charge(size, traffic, pacing);
                    output.Write(buffer.AsSpan(offset, size));
                    Written += size;
                    offset += size;
                    count -= size;
                }
            }

            /// <summary>Writes bounded span chunks and routes hashing through the array overload.</summary>
            public override void Write(ReadOnlySpan<byte> buffer)
            {
                while (!buffer.IsEmpty)
                {
                    int size = Math.Min(buffer.Length, Chunk);
                    var chunk = buffer.Slice(0, size);
                    if (hash == null)
                    {
                        pacer?.Charge(size, traffic, pacing);
                        output.Write(chunk);
                        Written += size;
                    }
                    else base.Write(chunk); // HashAlgorithm consumes byte arrays. Bound the temporary copy.
                    buffer = buffer.Slice(size);
                }
            }

            /// <summary>Flushes the underlying output while leaving it open.</summary>
            public override void Flush() => output.Flush();
            public override bool CanWrite => output.CanWrite;
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            /// <summary>Rejects reading from the write-only wrapper.</summary>
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            /// <summary>Rejects seeking so container writers can use a forward-only stream.</summary>
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            /// <summary>Rejects changing the length of the forward-only output.</summary>
            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}
