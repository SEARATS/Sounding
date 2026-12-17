// Sounding · Phase and frame review
//
// Purpose
//   Keep phase, scope, bookmark, and frame selections consistent across live and saved data.
// Responsibilities
//   Flatten expanded rows, index eligible retained frames, and reuse measurements while browsing drafts.

using System;
using System.Collections.Generic;

namespace Sounding
{
    // Recorder-owned rings never escape the refresh. The same selection rules
    // also apply to immutable evidence opened by the offline reader.
    internal sealed class PhaseReview
    {
        internal const int PageSize = 5;
        internal readonly struct Row
        {
            internal readonly PhaseStart Start;
            internal readonly Bookmark? End;
            internal readonly long Through;
            internal readonly string State;
            /// <summary>Captures display boundaries and status through the current review cutoff.</summary>
            internal Row(PhaseStart start, Bookmark? end, long through, string state)
            {
                Start = start;
                End = end;
                Through = through;
                State = state;
            }
        }

        private readonly Row[] rows = new Row[PhaseHistory.Capacity];
        private readonly bool[] collapsed = new bool[PhaseHistory.Capacity];
        private readonly int[] visible = new int[PhaseHistory.Capacity];
        private readonly long[] eligible = new long[CaptureHistory.FrameCapacity];
        private readonly ulong[] work = new ulong[CaptureHistory.FrameCapacity];
        private readonly PhaseTotals totals = new PhaseTotals();
        private readonly Bookmark[] marks = new Bookmark[MarkerHistory.Capacity + AnnotationBook.Capacity];
        private int recordedMarks;
        private long annotationVersion = -1;
        internal AnnotationBook? Notes { get; private set; }
        internal bool Annotated { get; set; }
        internal AnnotationBook? DisplayNotes => Annotated ? Notes : null;
        /// <summary>Projects the phase label and notes from the selected annotation view.</summary>
        internal Bookmark Display(PhaseStart phase) => DisplayNotes?.Display(phase.Marker, phase.Id) ?? phase.Marker;
        private int count, retained, selected = -1, worst, markCount, markIndex;
        private long? firstRaw, lastRaw;
        private Guid owner;
        private bool frozen, pinned;
        private int measuredPhase = -1;
        private bool measuredExclusive;

        internal int Phase { get; private set; }
        internal bool Exclusive { get; private set; }
        internal int VisibleCount { get; private set; }
        internal int Offset { get; private set; }
        internal long Frequency { get; private set; }
        internal ScopeStatistics? Statistics { get; private set; }
        internal bool CheckpointOnly { get; private set; }
        internal bool StoredCapture => stored != null;
        internal Row? Current => Phase == 0 ? (Row?)null : rows[Phase - 1];
        /// <summary>Maps a visible position to its phase or returns null beyond the displayed tree.</summary>
        internal Row? At(int position) => position < 0 || position >= VisibleCount ? (Row?)null : rows[visible[position]];
        /// <summary>Checks whether the next row descends from this one-based phase number.</summary>
        internal bool Branch(int number) => number > 0 && number < count && rows[number].Start.Depth > rows[number - 1].Start.Depth;
        /// <summary>Reads the saved collapse flag for a one-based phase number.</summary>
        internal bool Collapsed(int number) => collapsed[number - 1];
        internal long? SelectedFrame => selected < 0 ? (long?)null : eligible[selected];
        internal long? Slowest => retained == 0 ? (long?)null : eligible[worst];
        internal bool CanPrevious => selected > 0;
        internal bool CanNext => selected >= 0 && selected + 1 < retained;
        internal Bookmark? OriginalMark => markCount == 0 ? (Bookmark?)null : marks[markIndex];
        internal Bookmark? Mark => OriginalMark is Bookmark mark ? DisplayNotes?.Display(mark, mark.Reference) ?? mark : (Bookmark?)null;
        internal string? BookmarkId => OriginalMark?.Reference;
        internal string? Before => markIndex > 0 ? marks[markIndex - 1].Reference : null;
        internal string? After => markIndex + 1 < markCount ? marks[markIndex + 1].Reference : null;
        internal string? JumpIssue => Mark == null ? "No retained bookmarks." :
            CheckpointOnly ? "Checkpoints contain summaries only." :
            !(Mark.Value.Frame is long frame) ? "No frame was recorded at this bookmark." :
            !firstRaw.HasValue || frame < firstRaw || frame > lastRaw ? "This frame is no longer retained." :
            Find(frame) < 0 ? "Outside this scope. Choose Whole capture to inspect it." : null;
        internal bool CanJump => JumpIssue == null;

        /// <summary>Searches only eligible retained frame numbers and returns a negative result when absent.</summary>
        private int Find(long frame) => Array.BinarySearch(eligible, 0, retained, frame);

        /// <summary>Drops all selections, references, and cached reductions belonging to the previous recording.</summary>
        private void Reset(Guid id)
        {
            owner = id;
            Phase = Offset = markIndex = VisibleCount = retained = 0;
            measuredPhase = selected = -1;
            pinned = frozen = Exclusive = CheckpointOnly = false;
            savedFrames = null;
            stored = null;
            savedTotals = null;
            Notes = null;
            Annotated = false;
            annotationVersion = -1;
            recordedMarks = 0;
            Statistics = null;
            Array.Clear(collapsed, 0, count);
            Array.Clear(rows, 0, count);
            Array.Clear(marks, 0, markCount);
            count = markCount = 0;
        }

        /// <summary>Rebuilds visible rows in tree order and clamps the page after a collapse.</summary>
        private void Layout()
        {
            int hiddenBelow = PhaseHistory.DepthLimit;
            VisibleCount = 0;
            for (int i = 0; i < count; i++)
            {
                int depth = rows[i].Start.Depth;
                if (depth > hiddenBelow) continue;
                visible[VisibleCount++] = i;
                hiddenBelow = collapsed[i] ? depth : PhaseHistory.DepthLimit;
            }
            Offset = Math.Min(Offset, Math.Max(0, VisibleCount - 1) / PageSize * PageSize);
        }

        /// <summary>Applies one navigation action and rejects unavailable or stale targets.</summary>
        internal bool Choose(ViewCommand command, string? id = null)
        {
            switch (command)
            {
                case ViewCommand.SelectPhase:
                case ViewCommand.Expand:
                    for (int i = 0; i < count; i++)
                    {
                        if (rows[i].Start.Id != id) continue;
                        if (command == ViewCommand.SelectPhase) Phase = i + 1;
                        else if (Branch(i + 1))
                        {
                            collapsed[i] = !collapsed[i];
                            Layout();
                        }
                        return true;
                    }
                    return false;
                case ViewCommand.EarlierPhases:
                    Offset = Math.Max(0, Offset - PageSize);
                    return true;
                case ViewCommand.LaterPhases:
                    if (Offset + PageSize < VisibleCount) Offset += PageSize;
                    return true;
                case ViewCommand.Scope:
                    if (Phase == 0) return false;
                    Exclusive = !Exclusive;
                    return true;
                case ViewCommand.WholeCapture:
                    Phase = 0;
                    Exclusive = false;
                    return true;
                case ViewCommand.SelectBookmark:
                    for (int i = 0; i < markCount; i++)
                        if (marks[i].Reference == id) { markIndex = i; return true; }
                    return false;
                case ViewCommand.JumpBookmark:
                    if (!CanJump || id != null && id != BookmarkId) return false;
                    selected = Find(marks[markIndex].Frame!.Value);
                    break;
                case ViewCommand.Previous when CanPrevious: selected--; break;
                case ViewCommand.Next when CanNext: selected++; break;
                case ViewCommand.Latest when retained > 0: selected = retained - 1; break;
                case ViewCommand.Worst when retained > 0: selected = worst; break;
                default: return false;
            }
            pinned = command != ViewCommand.Latest;
            return true;
        }

        /// <summary>Copies current review data and recomputes frozen statistics only when needed for the selected scope.</summary>
        internal void Refresh(CaptureSession session, CaptureViews views, bool showStatistics)
        {
            var id = CapturePanel.Identity(session);
            if (id != owner) Reset(id);
            var held = session.Frozen;
            var history = held?.History ?? (session.IsSampling ? session.History : null);
            if (history == null)
            {
                if (count != 0 || retained != 0 || markCount != 0) Reset(id);
                return;
            }
            bool changed = Phase != measuredPhase || Exclusive != measuredExclusive;
            if (!frozen || changed || showStatistics && !Statistics.HasValue)
            {
                Frequency = session.Clock.Frequency;
                long cutoff = held?.CutoffTicks ?? session.Clock.ReadTicks();
                long segment = (held?.LastSegment ?? session.CurrentSegment!).Number;
                var phases = history.Phases;
                bool layout = count != phases.Count;
                count = phases.Count;
                for (int i = 0; i < count; i++)
                {
                    var p = phases[i];
                    rows[i] = new Row(p.Start, p.End, p.EndTicks ?? cutoff,
                        p.State == PhaseState.Active ? "Active" : p.State == PhaseState.Completed ? "Completed" : "Truncated");
                }
                if (layout) Layout();
                var mark = BookmarkId;
                recordedMarks = markCount = history.Bookmarks.Count;
                annotationVersion = -1;
                markIndex = 0;
                for (int i = 0; i < markCount; i++)
                {
                    marks[i] = history.Bookmarks[i];
                    if (marks[i].Reference == mark) markIndex = i;
                }
                if (held != null && Annotated && mark?.StartsWith("A", StringComparison.Ordinal) == true)
                {
                    Present(held.Annotations, held.StartTicks);
                    Choose(ViewCommand.SelectBookmark, mark);
                }
                Index(history.Frames, false, pinned || frozen ? SelectedFrame : null);
                frozen = held != null;
                Statistics = showStatistics ? PhaseSnapshot.Review(history, (ulong)Frequency, cutoff,
                    segment, Phase, Exclusive, totals, work, validRetained) : (ScopeStatistics?)null;
            }
            if (held == null) return;
            Present(held.Annotations, held.StartTicks);
            if (SelectedFrame is long number) views.Select(session, id, number);
            else views.ClearSelection();
        }

        private int validRetained;

        // Switching views only changes labels and the selectable bookmark list.
        // Neither the frame index nor the cumulative reducer sees an annotation.
        /// <summary>Updates the optional draft and retrospective bookmark list without rebuilding measurement data.</summary>
        internal void Present(AnnotationBook book, long start)
        {
            if (Notes != book) annotationVersion = -1;
            Notes = book;
            int count = Annotated ? book.Additions.Count : 0;
            if (annotationVersion == book.Version && markCount == recordedMarks + count) return;
            annotationVersion = book.Version;
            for (int i = 0; i < count; i++)
            {
                var mark = book.Additions[i];
                mark.Elapsed = (mark.Ticks - start) / (double)Frequency;
                marks[recordedMarks + i] = mark;
            }
            markCount = recordedMarks + count;
            if (markIndex >= markCount) markIndex = 0;
        }
        internal ulong? SlowestTicks { get; private set; }

        /// <summary>Indexes eligible retained frames and preserves an existing selection when it still belongs.</summary>
        private void Index(IHistoryView<FrameRecord>? frames, bool reopened, long? previous)
        {
            measuredPhase = Phase;
            measuredExclusive = Exclusive;
            int last = Phase;
            if (Phase != 0 && !Exclusive)
                while (last < count && rows[last].Start.Depth > rows[Phase - 1].Start.Depth) last++;
            retained = validRetained = worst = 0;
            firstRaw = lastRaw = null;
            SlowestTicks = null;
            int child = Phase;
            for (int i = 0; frames != null && i < frames.Count; i++)
            {
                var frame = frames[i];
                firstRaw ??= frame.Number;
                lastRaw = frame.Number;
                if (Phase != 0)
                {
                    if (frame.EndTicks <= frame.StartTicks) continue;
                    if (!reopened)
                    {
                        if (frame.Phase < Phase || frame.Phase > last) continue;
                    }
                    else
                    {
                        // Disk frames have no owner column. Walk ordered child intervals
                        // once, using the same (begin, end] rule as the recorder.
                        long end = frame.EndTicks;
                        var parent = rows[Phase - 1];
                        if (end <= parent.Start.Marker.Ticks || end > parent.Through) continue;
                        if (Exclusive)
                        {
                            while (child < count && rows[child].Start.Depth > parent.Start.Depth &&
                                rows[child].Through < end) child++;
                            if (child < count && rows[child].Start.Depth > parent.Start.Depth &&
                                end > rows[child].Start.Marker.Ticks) continue;
                        }
                    }
                }
                ulong ticks = unchecked((ulong)(frame.EndTicks - frame.StartTicks));
                if (ticks > 0) validRetained++;
                // Strict comparison leaves the earliest frame selected when durations tie.
                if (!SlowestTicks.HasValue || ticks > SlowestTicks.Value)
                {
                    worst = retained;
                    SlowestTicks = ticks;
                }
                eligible[retained++] = frame.Number;
            }
            selected = previous.HasValue ? Find(previous.Value) : -1;
            if (selected < 0)
            {
                selected = retained - 1;
                pinned = false;
            }
        }

        private IReadOnlyList<PhaseSummary>? stored;
        private IHistoryView<FrameRecord>? savedFrames;
        private ScopeStatistics? savedTotals;
        /// <summary>Initializes offline review from a single recording or checkpoint.</summary>
        /// <param name="phases">Verified phase rows in Begin order.</param>
        /// <param name="state">Resolves display status by zero-based row, including recovery status.</param>
        /// <param name="frequency">Recording clock ticks per second.</param>
        /// <param name="capture">Whole-capture statistics, or null when the recording lacks them.</param>
        /// <param name="frames">Retained frames in order, or null for checkpoint-only review.</param>
        /// <param name="bookmarks">Recorded bookmarks at the same cutoff.</param>
        /// <param name="selection">Preferred frame number, or null to use the latest eligible frame.</param>
        /// <remarks>Replaces previous selections. Keep the supplied phase and frame data stable during review.</remarks>
        internal void Open(IReadOnlyList<PhaseSummary> phases, Func<int, string> state, long frequency,
            ScopeStatistics? capture, IHistoryView<FrameRecord>? frames, IReadOnlyList<Bookmark> bookmarks, long? selection)
        {
            Reset(Guid.Empty);
            Frequency = frequency;
            stored = phases;
            CheckpointOnly = frames == null;
            savedFrames = frames;
            savedTotals = capture;
            count = phases.Count;
            for (int i = 0; i < count; i++)
            {
                var p = phases[i];
                rows[i] = new Row(p.Start, p.End, p.ThroughTicks, state(i));
            }
            Layout();
            recordedMarks = markCount = bookmarks.Count;
            for (int i = 0; i < markCount; i++) marks[i] = bookmarks[i];
            ReadScope(selection);
        }

        /// <summary>Applies an offline command and reloads statistics if it changed the measured scope.</summary>
        internal bool Inspect(ViewCommand command, string? id = null)
        {
            if (stored == null || !Choose(command, id)) return false;
            if (Phase != measuredPhase || Exclusive != measuredExclusive) ReadScope(SelectedFrame);
            return true;
        }

        /// <summary>Rebuilds navigation from saved rows and selects the matching stored totals.</summary>
        private void ReadScope(long? selection)
        {
            Index(savedFrames, true, selection);
            Statistics = Phase == 0 ? savedTotals :
                Exclusive ? stored![Phase - 1].Exclusive : stored![Phase - 1].Inclusive;
        }
    }
}
