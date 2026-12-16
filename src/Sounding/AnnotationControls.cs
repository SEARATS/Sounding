using System;
using System.Threading.Tasks;

namespace Sounding
{
    /// <summary>Routes review edits to the frozen draft. Only the panel that owns
    /// a manual capture can edit or release it. Browsing remains independent.</summary>
    internal sealed partial class CapturePanel
    {
        internal bool NotesTab { get; private set; }
        private bool editingBookmark, finishAfterSave;
        internal string? NoteId => editingBookmark ? Review.BookmarkId : Review.Current?.Start.Id;
        internal bool EditingBookmark => editingBookmark;

        internal string Original(string field)
        {
            var original = editingBookmark ? Review.OriginalMark : Review.Current?.Start.Marker;
            return field switch
            {
                "label" => original?.Label ?? "",
                "category" => original?.Category ?? "",
                "note" => original?.Note ?? "",
                "closing" when !editingBookmark => Review.Current?.End?.Note ?? "",
                _ => ""
            };
        }

        internal string NoteText(string field)
        {
            if (!NotesTab) return "";
            if (field == "investigation") return Review.DisplayNotes?.Get("", "note") ?? "";
            return NoteId is string id ? Review.DisplayNotes?.Get(id, field) ?? Original(field) : "";
        }

        // Text events from a retired visual belong only to the ID painted in that visual.
        internal void EditNote(CaptureSession session, Guid target, string? paintedId, string field, string? text)
        {
            if (!NotesTab || Confirmation != ViewCommand.None || session.External || target != Identity(session) ||
                target != Target || session.State != CaptureState.Frozen || !(Review.DisplayNotes is AnnotationBook book) ||
                !book.Available || book != session.Frozen!.Annotations) return;
            bool general = field == "investigation";
            if (!general && (paintedId == null || paintedId != NoteId || field == "closing" && editingBookmark)) return;
            string id = general ? "" : paintedId!;
            if (text == Original(field)) text = null;
            if (general) field = "note";
            book.Set(id, field, text);
            Message = text != null && !AnnotationBook.ValidText(id, field, text)
                ? "Check length, blank labels, paths, and identifying text before saving."
                : book.Dirty ? "Unsaved edits. The original recording stays unchanged." : "No unsaved edits.";
        }

        private void Annotate(ViewCommand command, CaptureSession session)
        {
            var held = session.Frozen!;
            var book = held.Annotations;
            if (command == ViewCommand.NotesTab)
            {
                NotesTab = true;
                PhasesTab = false;
                editingBookmark = Review.Phase == 0;
                Review.Annotated = true;
            }
            else if (command == ViewCommand.AnnotationView) Review.Annotated = !Review.Annotated;
            else if (!NotesTab) return;
            else if (command == ViewCommand.NotePhase || command == ViewCommand.NoteBookmark)
                editingBookmark = command == ViewCommand.NoteBookmark;
            else if (session.External || session.State != CaptureState.Frozen || !book.Available) return;
            else if (command == ViewCommand.SaveNotes) { SaveNotes(session, false); return; }
            else if (!Review.Annotated) return;
            else if (command == ViewCommand.AddRetrospective)
            {
                if (book.Additions.Count >= AnnotationBook.Capacity) return;
                var frame = Views.Selected(session);
                long ticks = frame?.EndTicks ?? Review.Current?.Start.Marker.Ticks ?? held.CutoffTicks;
                string id = book.Add(frame?.Number, ticks, "Review bookmark", "Review", "");
                Review.Present(book, held.StartTicks);
                Review.Choose(ViewCommand.SelectBookmark, id);
                editingBookmark = true;
                Message = frame.HasValue ? "Added " + id + " at frame " + frame.Value.Number + "." :
                    "Added " + id + " without a frame. Navigation is unavailable.";
            }
            else
            {
                string field = command switch
                {
                    ViewCommand.RestoreLabel => "label", ViewCommand.RestoreCategory => "category",
                    ViewCommand.RestoreNote => "note", ViewCommand.RestoreClosing => "closing",
                    _ => "investigation"
                };
                EditNote(session, Target, NoteId, field, null);
            }
            Review.Present(book, held.StartTicks);
        }

        private void SaveNotes(CaptureSession session, bool finish)
        {
            var frozen = session.Frozen;
            if (session.External || session.State != CaptureState.Frozen || !(frozen?.PublishedPath is string path) ||
                !frozen.Annotations.Dirty || frozen.AnnotationWrite != null) return;
            finishAfterSave = finish;
            var book = frozen.Annotations;
            frozen.AnnotationWrite = Task.Run(() => book.TrySave(path));
            Message = "Saving annotations…";
        }

        private static string SaveProblem(AnnotationBook book) =>
            "Recording saved. Annotations were not saved (" + book.Error + "). " + book.Correction;

        // Poll even with the panel closed. A Save and Finish decision takes effect
        // only once, against the same capture, after a successful atomic rename.
        internal void PollNotes(CaptureSession session)
        {
            var frozen = session.Frozen;
            if (frozen?.AnnotationWrite?.IsCompleted != true) return;
            frozen.AnnotationWrite = null;
            var book = frozen.Annotations;
            Message = book.Dirty ? SaveProblem(book) : "Annotations saved.";
            if (finishAfterSave && !book.Dirty) session.Finish(frozen.LastSegment.CaptureId);
            finishAfterSave = false;
        }
    }
}
