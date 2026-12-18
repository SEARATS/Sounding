# Sounding design

- [Architecture overview](architecture-overview.md) covers the plugin components, game and mod integrations, and capture lifecycle.
- [Development specification](performance-analyzer-design.md) describes the measurements, design constraints, and release criteria.
- [Windows and Linux through Proton](performance-analyzer-design.md#windows-and-linux-through-proton) describes the shared plugin, environment-specific measurements, and the evidence needed to claim support.
- [Build guide](../building.md) covers the staged package, [capture publication](../building.md#publish-a-baseline-capture), and [offline reader](../building.md#reopen-a-capture-offline).

## Planned behavior and task acceptance

The [verified baseline](../verification/milestone-1.md) gives the actual support limits. These numbered sections specify later work. Use the [plan](../implementation-plan.md) for order and the [verification register](../verification/planned-tests.md) for open checks.

| Sections | Reference | Start here when you need to… |
|---|---|---|
| 1–13 | [Recorder, ownership, and release scope](recording.md) | Set up an installation or recover a request |
| 14–28 | [Recording controls, bookmarks, and investigation phases](controls.md) | Operate the panel or understand a recording action |
| 29–47 | [Inspection, utilities, and automated recording](cli.md) | Choose a command or check write budgets |
| 48–70 | [External Control protocol and recovery](external-control.md) | Build an external controller |
| 71–95 | [Protocol files, CLI JSON, and diagnostics](wire-format.md) | Parse results and diagnose errors |
| 96–117 | [Checkpoints, storage, and recording evidence](storage.md) | Read a recording or recover a checkpoint |
| 118–133 | [Version policy and recording task acceptance](recording-tasks.md) | Verify compatibility, identity, commands, and exports |
| 134–141 | [Investigation task acceptance](investigation-tasks.md) and [phase CSV columns](phase-table.md) | Check timing, phase selection, and annotations |
| 142–153 | [Client and CLI task acceptance](client-tasks.md) | Deliver a client, command, or combined package |
| 154–160 | [Unattended qualification and milestone exit](qualification.md) | Prove repeatable operation and recovery |
| 161–167 | [UI compatibility, investigations, and instrumentation costs](later-milestones.md) | Qualify UI compatibility, [caller analysis](later-milestones.md#167--method-and-caller-analysis), attribution, and cost |

[Guide drafts and release gates](../preview-schedule.md) · [Automation guide](../guides/integrators.md)

The development specification was imported from [Keel PR #55](https://github.com/SEARATS/sp-rats-keel/pull/55) at [5b48ac3](https://github.com/SEARATS/sp-rats-keel/pull/55/commits/5b48ac30bae20717a00397c4c9e80187930b51e5).
