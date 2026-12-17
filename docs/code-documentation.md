# Documenting Sounding code

Write for the developer who will call a method or change its implementation. Explain what the caller can rely on and what the maintainer could easily break. Apply this standard to new files and to the code you change. The [scheduled reviews](implementation-plan.md#milestone-2-code-documentation) cover existing files.

## File headers

Start each hand-written source file with a dedicated header. Include tests, XAML views, build and project files, and workflows. Use the file format’s comment syntax and keep any required preamble first. Keep the header separate from XML documentation on a type or member. Leave generated files to their generator.

Identify **Sounding and the component**, then give the **Purpose** and **Responsibilities**. In a partial type, explain the part this file owns. A line per section is enough for a small file. Add **Design considerations**, **Threading and performance**, **Related components**, or **Design references** when they help someone change the file safely. Leave authors, dates, versions, and revision history to Git.

For example, [AnnotationFile.cs](../src/Sounding/AnnotationFile.cs) handles storage for the draft in [AnnotationBook.cs](../src/Sounding/AnnotationBook.cs).

```csharp
// -----------------------------------------------------------------------------
// Sounding
// Recording annotation storage
// -----------------------------------------------------------------------------
//
// Purpose
//   Save review edits separately so the original recording stays unchanged.
//
// Responsibilities
//   - Read the annotations shared by matching ZIP and directory copies.
//   - Check the session and capture GUIDs before applying or saving edits.
//   - Detect conflicting revisions and retain the draft if a save fails.
//
// Threading and performance
//   The worker owns the draft during a save and uses the shared I/O budget.
//
// Related components
//   AnnotationBook.cs, CaptureReader.cs, and CaptureWriter.cs
//
// Design references
//   Sections 22, 35, and 141 of the development specification.
//
// -----------------------------------------------------------------------------
```

For a shorter XML example, see [Directory.Build.props](../Directory.Build.props). In a test fixture, identify the behavior under test and what would count as a failure. In XAML, explain which part of the interface the view owns.

## Methods and callers

**Give an integration method a full XML contract** if another developer is expected or likely to call it when integrating with Sounding. Check the intended audience, examples, and actual call sites. A public method on an internal test helper can still need only a summary. Review the [Sounding.Client entry points](guides/integrators.md#read-a-session-from-net) from the caller’s perspective. For example, [RecoverAsync](../src/Sounding.Client/Recovery.cs) distinguishes a successful lookup from the outcome of the original request.

- Write a `<summary>`, a `<param>` for every parameter, a `<typeparam>` for every generic type parameter, and a `<returns>` for a returned value.
- Describe relevant units, accepted ranges, nulls, side effects, and failures. Say what remains true after a timeout or cancellation when a caller might retry.
- Add `<exception>`, `<remarks>`, examples, and cross-references where they help the caller use the method correctly.

Suppose a third-party adapter distinguishes an unknown bookmark from a missing override. Its interface could document the difference like this.

```csharp
/// <summary>Looks up the note override for a recorded bookmark.</summary>
/// <param name="id">The bookmark identifier from the original recording.</param>
/// <returns>
/// The replacement text, an empty string for a cleared note, or
/// <see langword="null"/> to keep the recorded note.
/// </returns>
/// <exception cref="System.Collections.Generic.KeyNotFoundException">
/// The recording has no bookmark with this identifier.
/// </exception>
string? GetNoteOverride(string id);
```

**Give every other method a concise XML summary**, including private helpers and tests. Explain the outcome or a condition the name leaves unclear. Omit routine parameter and return tags. For example, the draft lookup in [AnnotationBook.cs](../src/Sounding/AnnotationBook.cs) needs only the meaning of a missing entry.

```csharp
/// <summary>Returns the override, or null to keep the original value.</summary>
internal string? Get(string id, string field) =>
    edits.TryGetValue((id, field), out var value) ? value : null;
```

Use ordinary comments for local functions that need clarification. The C# compiler reports CS1587 for XML documentation on a local function.

## Other declarations and inline comments

Skip comments when a name or the containing declaration’s documentation makes the meaning clear. Document individual fields, constants, enum values, local variables, and other declarations only when they are unusually obscure or complex. One comment can explain a related group.

```csharp
// To detect unsaved changes, compare text overrides with their saved values.
// Added bookmarks can only be appended, so their saved count is enough.
private Dictionary<(string, string), string>? saved;
private int savedCount;
```

Place the reason beside the decision. Useful topics include thread ownership, lock ordering, lifecycle transitions, allocation limits, units, rounding, and assumptions behind statistics. For a game, Unity, BepInEx, or Proton workaround, describe the behavior it addresses and link the evidence when useful. Use short section comments when distinct stages in a long method would otherwise be hard to follow.

```csharp
// Two edits can share a filesystem timestamp. Compare the saved bytes
// before replacing the file so a second edit does not go unnoticed.
```

In [AnnotationFile.cs](../src/Sounding/AnnotationFile.cs), the staging file coordinates Sounding writers. An editor that ignores the stage can still write between the comparison and replacement. Keep that limitation clear. Omit line-by-line narration, ordinary language tutorials, and repetition of the header or summary.

## Build and review

[Directory.Build.props](../Directory.Build.props) enables XML output alongside the assemblies. [Directory.Build.targets](../Directory.Build.targets) appends CS1591 to the SDK’s warning exclusions because visibility alone cannot determine the right level of detail. Malformed XML, mismatched parameter tags, and unresolved references still produce warnings. A clean build cannot tell whether a summary is missing, an example is accurate, or a caller needs a fuller contract.

Before submitting a change, check the header against the file’s current responsibilities, read the integration contracts as a caller, and check the other methods for summaries. Remove stale comments, verify examples against the code and tests, and investigate new XML warnings from the [build](building.md#build-stage-and-test).
