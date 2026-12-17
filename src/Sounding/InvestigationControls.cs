// Sounding · Investigation input
//
// Purpose
//   Keep manual shortcuts and editable descriptions consistent with recorder ownership.
// Responsibilities
//   Consume key edges, retain prepared text, and submit validated bookmarks and phase boundaries.

using System;
using System.Globalization;

namespace Sounding
{
    internal sealed class ShortcutGate
    {
        private bool held;

        // A blocked edge is consumed too. Refocusing, ending a text edit, or
        // releasing one of two conflicting keys cannot synthesize another press.
        /// <summary>Accepts one focused, unambiguous edge outside text entry and latches even a rejected chord.</summary>
        internal bool Press(ViewCommand command, bool conflict, bool focused, bool editing)
        {
            bool down = conflict || command != ViewCommand.None;
            bool pressed = down && !held && !conflict && focused && !editing;
            held = down;
            return pressed;
        }

        /// <summary>Normalizes a single phase key and excludes the fixed Mark, Stop, and Discard letters.</summary>
        internal static char? Binding(string value)
        {
            if (value.Length != 1) return null;
            char key = char.ToUpperInvariant(value[0]);
            return key >= 'A' && key <= 'Z' && key != 'M' && key != 'S' && key != 'D' ? key : (char?)null;
        }
    }

    internal sealed partial class CapturePanel
    {
        internal string BeginHint { get; set; } = "";
        internal string EndHint { get; set; } = "";
        internal bool PhasesTab { get; private set; }
        internal string SessionText { get; private set; } = "";
        internal string CaptureText { get; private set; } = "";
        internal string PhaseLabel { get; set; } = "";
        internal string PhaseCategory { get; set; } = "";
        internal string PhaseNote { get; set; } = "";
        internal string ClosingNote { get; set; } = "";
        private Guid described;
        private bool wasExternal;
        private bool initialized;

        /// <summary>Reloads descriptions when the capture or owner changes and clears phase inputs on replacement.</summary>
        internal void SyncDescriptions(CaptureSession session)
        {
            var id = Identity(session);
            if (initialized && id == described && wasExternal == session.External) return;
            if (initialized && described != Guid.Empty && described != id)
                PhaseLabel = PhaseNote = ClosingNote = PhaseCategory = "";
            initialized = true;
            described = id;
            wasExternal = session.External;
            SessionText = session.SessionName ?? "";
            CaptureText = session.CaptureName ?? "";
            Scenario = session.Scenario ?? "";
        }

        /// <summary>Routes a current, editable field to prepared phase text or the recorder description.</summary>
        internal void Edit(CaptureSession session, Guid target, string field, string value)
        {
            if (target != Identity(session) || !session.MayDescribe || Confirmation != ViewCommand.None) return;
            SyncDescriptions(session);
            switch (field)
            {
                case "SessionName" when !session.NameLocked: SessionText = value; break;
                case "CaptureName" when !session.CaptureNameLocked: CaptureText = value; break;
                case "Scenario": Scenario = value; break;
                case "PhaseLabel": PhaseLabel = value; return;
                case "PhaseCategory": PhaseCategory = value; return;
                case "PhaseNote": PhaseNote = value; return;
                case "ClosingNote": ClosingNote = value; return;
                default: return;
            }
            session.Describe(target, SessionText, CaptureText, Scenario);
        }

        /// <summary>Uses prepared text for a manual shortcut when no confirmation owns input.</summary>
        internal void Shortcut(ViewCommand command, CaptureSession session)
        {
            if (Confirmation == ViewCommand.None) Investigate(command, session, true, null);
        }

        /// <summary>Validates prepared input and uses the painted End target when supplied.</summary>
        private void Investigate(ViewCommand command, CaptureSession session, bool keyboard, string? pinnedEnd)
        {
            if (session.External || !session.IsSampling || !(session.CaptureId is Guid id)) return;
            var history = session.History!;
            var phases = history.Phases;
            bool end = command == ViewCommand.EndPhase;
            bool begin = command == ViewCommand.BeginPhase;
            if (!begin && !end && command != ViewCommand.Mark) return;
            string note = end ? ClosingNote : PhaseNote;
            if ((!end && (!RecordingText.Valid(PhaseLabel, 96, keyboard || !begin) ||
                !RecordingText.Valid(PhaseCategory, 32, true))) || !RecordingText.Valid(note, 256, true))
            {
                Message = "Use a label up to 96 characters, a category up to 32, and notes up to 256. Omit paths and personal details.";
                return;
            }
            string? label = PhaseLabel.Length == 0 ? null : PhaseLabel;
            string? category = PhaseCategory.Length == 0 ? null : PhaseCategory;
            if (command == ViewCommand.Mark)
            {
                if (session.ManualBookmark(id, label, category, note)) Message = "Bookmark added.";
                return;
            }
            if (begin && label == null) label = "Phase " + (phases.Count + 1).ToString("D4", CultureInfo.InvariantCulture);
            var error = session.MarkPhase(null, id, begin ? PhaseAction.Begin : PhaseAction.End,
                end ? pinnedEnd ?? phases.Active?.Start.Id : null, end ? null : label, category, note, out var phase, out _);
            if (error != null)
            {
                Message = error switch
                {
                    "phase_capacity_reached" => "All 256 phases used. End a phase or add a bookmark.",
                    "phase_depth_limit" => "End the innermost phase before beginning another at depth eight.",
                    "no_active_phase" => "Begin a phase first.",
                    _ => "Phase changed. Check the active phase and try again."
                };
                return;
            }
            if (begin) PhaseLabel = PhaseNote = "";
            else ClosingNote = "";
            Message = (begin ? "Began " : "Ended ") + phase.Id + ".";
        }
    }
}
