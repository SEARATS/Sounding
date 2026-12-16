// Sounding · Controller storage fixture
//
// Purpose
//   Verify installation-wide controller and pending request storage without the game.
// Responsibilities
//   Check concurrent creation, persistence, workflow isolation, and compatible records.
//   Refuse unsafe writes before publication and keep observations available.
// Design references
//   Sections 57–59, 110, and 144 of the development specification.

using System.Text.Json.Nodes;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Client.Tests;

internal static class ControllerStorageFixture
{
    /// <summary>Exercises persistence and storage failures in separate fixture installations.</summary>
    internal static async Task RunAsync(string root)
    {
        await PersistenceAsync(Game(Path.Combine(root, "persist")), root);
        Records(Game(Path.Combine(root, "records")));
        await DenialsAsync(Game(Path.Combine(root, "denials")));
        await BudgetsAsync(root);
    }

    /// <summary>Races first use, leaves independent mutations pending, and reopens their relocated installation.</summary>
    private static async Task PersistenceAsync(Installation game, string root)
    {
        const string workflow = "benchmark";
        const int callers = 8;
        using var start = new Barrier(callers);
        var initial = await Task.WhenAll(Enumerable.Range(0, callers).Select(_ => Task.Factory.StartNew(() =>
        {
            Check(start.SignalAndWait(TimeSpan.FromSeconds(15)), "The first-use callers did not reach the barrier.");
            return ControlClient.Open(game, workflow);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        var named = initial[0];
        var shared = ControlClient.Open(game);
        Check(named.ControllerId != Guid.Empty && initial.All(c => c.ControllerId == named.ControllerId),
            "Simultaneous first use assigned different controller GUIDs.");
        Check(named.ControllerId != shared.ControllerId && shared.ControllerId == ControlClient.Open(game, "default").ControllerId,
            "The omitted name did not select a separate, persistent default controller.");
        CheckIdentity(game, workflow, named.ControllerId);
        CheckIdentity(game, "default", shared.ControllerId);

        Guid session = Guid.NewGuid();
        WriteSnapshot(game, session);
        await ObserveAsync(game, named);
        await ObserveAsync(game, shared, capabilities: true);
        Check(named.PendingRequests().Count == 0 && shared.PendingRequests().Count == 0 &&
            !Directory.Exists(Pending(game, workflow)) && !Directory.Exists(Pending(game, "default")),
            "Snapshot or live observation created pending storage.");
        Guid namedRequest = await LeavePendingAsync(game, named, workflow);
        Guid defaultRequest = await LeavePendingAsync(game, shared, "default");

        Guid restarted = Guid.NewGuid();
        WriteSnapshot(game, restarted);
        var restartedNamed = ControlClient.Open(Installation.Open(game.GameDirectory), workflow);
        Check(restartedNamed.ControllerId == named.ControllerId && (await restartedNamed.ReadSnapshotAsync()).SessionId == restarted &&
            restartedNamed.PendingRequests().SequenceEqual(new[] { namedRequest }),
            "Reopening against a new game session changed the workflow's saved state.");
        string relocated = Path.Combine(root, "relocated");
        Directory.Move(game.GameDirectory, relocated);
        var moved = Installation.Open(relocated);
        var reopenedNamed = ControlClient.Open(moved, workflow);
        var reopenedDefault = ControlClient.Open(moved);
        Check(reopenedNamed.ControllerId == named.ControllerId && reopenedDefault.ControllerId == shared.ControllerId &&
            reopenedNamed.PendingRequests().SequenceEqual(new[] { namedRequest }) &&
            reopenedDefault.PendingRequests().SequenceEqual(new[] { defaultRequest }) &&
            (await reopenedNamed.ReadSnapshotAsync()).SessionId == restarted && !File.Exists(Slot(moved)),
            "Relocation changed controller identities, mixed pending requests, or republished a mutation.");

        var independent = ControlClient.Open(Game(Path.Combine(root, "independent")), workflow);
        Check(independent.ControllerId != named.ControllerId && independent.PendingRequests().Count == 0,
            "The same name in a new installation inherited another installation's state.");
    }

    /// <summary>Checks the exact controller path and the required stored identity fields.</summary>
    private static void CheckIdentity(Installation game, string name, Guid id)
    {
        string path = Identity(game, name);
        Check(Directory.EnumerateDirectories(Controllers(game)).Contains(Controller(game, name), StringComparer.Ordinal) &&
            Directory.EnumerateFiles(Controller(game, name)).Contains(path, StringComparer.Ordinal),
            "Controller storage used different casing or a different location.");
        var data = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Check(data["file_type"]!.GetValue<string>() == "sounding.client.controller" &&
            data["schema_version"]!.GetValue<string>() == "1.0" && data["controller_name"]!.GetValue<string>() == name &&
            data["controller_guid"]!.GetValue<Guid>() == id && id != Guid.Empty,
            "The persisted controller record did not identify the selected workflow.");
    }

    /// <summary>Rejects unsafe names and records in place, and preserves a compatible newer minor version.</summary>
    private static void Records(Installation game)
    {
        foreach (string name in new[] { "", ".", "..", "../escape", "sub/path", @"sub\path", "C:escape", "NUL", "cOm1.txt",
            "bad?name", "bad\0name", "trailing.", "trailing " })
            RejectOpen(game, name);

        const string nameUnderTest = "workflow";
        var original = ControlClient.Open(game, nameUnderTest);
        string path = Identity(game, nameUnderTest);
        string valid = File.ReadAllText(path);
        RejectOpen(game, "Workflow");
        Check(File.ReadAllText(path) == valid, "A case-conflicting name changed the original identity.");
        foreach (string invalid in new[]
        {
            "{", "[]", "{}", valid.Replace("1.0", "2.0"), valid.Replace("1.0", "1.invalid"),
            valid.Replace("sounding.client.controller", "sounding.external_control.session"),
            valid.Replace(nameUnderTest, "another"), valid.Replace(original.ControllerId.ToString("D"), Guid.Empty.ToString("D")),
        })
        {
            Check(invalid != valid, "A malformed controller fixture still contained the original bytes.");
            File.WriteAllText(path, invalid);
            RejectOpen(game, nameUnderTest);
            Check(File.ReadAllText(path) == invalid && !File.Exists(Slot(game)), "An invalid identity was replaced or used.");
        }

        var newer = JsonNode.Parse(valid)!.AsObject();
        newer["schema_version"] = "1.12";
        newer["future"] = new JsonObject { ["enabled"] = true };
        string compatible = newer.ToJsonString();
        File.WriteAllText(path, compatible);
        Check(ControlClient.Open(game, nameUnderTest).ControllerId == original.ControllerId && File.ReadAllText(path) == compatible,
            "Opening a compatible newer record changed its identity or discarded its additional fields.");
    }

    /// <summary>Uses cross-platform path obstructions and, on Linux, denied writes over an existing record.</summary>
    private static async Task DenialsAsync(Installation game)
    {
        const string name = "denied";
        const string obstruction = "Keep this existing file";
        Directory.CreateDirectory(game.ClientDirectory);
        File.WriteAllText(Controllers(game), obstruction);
        WriteSnapshot(game, Guid.NewGuid());
        RejectOpen(game, name);
        await ObserveAsync(game, new ControlClient(game, Guid.NewGuid()));
        Check(File.ReadAllText(Controllers(game)) == obstruction, "Identity creation changed the obstructing file.");
        File.Delete(Controllers(game));

        var client = ControlClient.Open(game, name);
        string identity = File.ReadAllText(Identity(game, name));
        File.WriteAllText(Pending(game, name), obstruction);
        await RejectMutationAsync(game, client);
        await ObserveAsync(game, client, capabilities: true);
        Check(File.ReadAllText(Pending(game, name)) == obstruction && File.ReadAllText(Identity(game, name)) == identity,
            "The blocked Pending path or controller identity changed.");
        File.Delete(Pending(game, name));

        if (!OperatingSystem.IsLinux()) return;
        await DenyWritesAsync(Controllers(game), () =>
        {
            RejectOpen(game, "new-controller", "permission_denied");
            return Task.CompletedTask;
        });
        Guid id = await LeavePendingAsync(game, client, name);
        string path = Path.Combine(Pending(game, name), id + ".json");
        byte[] previous = File.ReadAllBytes(path);
        await DenyWritesAsync(Pending(game, name), async () =>
        {
            await RejectMutationAsync(game, client, "permission_denied");
            await ObserveAsync(game, client);
            Check(client.PendingRequests().SequenceEqual(new[] { id }) && File.ReadAllBytes(path).SequenceEqual(previous) &&
                File.ReadAllText(Identity(game, name)) == identity, "A denied write damaged an existing controller or pending record.");
        });
    }

    /// <summary>Removes directory write permissions and exercises denial where the process cannot bypass them.</summary>
    private static async Task DenyWritesAsync(string path, Func<Task> verify)
    {
        if (!OperatingSystem.IsLinux()) return;
        var mode = File.GetUnixFileMode(path);
        File.SetUnixFileMode(path, mode & ~(UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite));
        try
        {
            string probe = Path.Combine(path, "permission-probe");
            try { File.WriteAllText(probe, ""); }
            catch (UnauthorizedAccessException)
            {
                await verify();
                return;
            }
            File.Delete(probe);
            Console.WriteLine("  The fixture process can bypass Linux directory write permissions.");
        }
        finally { File.SetUnixFileMode(path, mode); }
    }

    /// <summary>Checks the native identity and mapped Proton pending paths independently of filesystem limits.</summary>
    private static async Task BudgetsAsync(string root)
    {
        const string name = "default";
        const int overBudget = 241;
        string nativePrefix = Path.Combine(root, "native-");
        int identitySuffix = Path.Combine("BepInEx", "Sounding", "Client", "Controllers", name, "controller.json").Length + 1;
        var native = Game((nativePrefix + "海🌊").PadRight(overBudget - identitySuffix, 'x'));
        RejectOpen(native, name, "path_budget_exceeded");
        Check(!File.Exists(Identity(native, name)), "An over-budget identity was created.");

        var game = Game(Path.Combine(root, "mapped"));
        var client = ControlClient.Open(game);
        string candidate = Path.Combine(Pending(game, name), Guid.NewGuid() + ".json");
        int pendingSuffix = candidate.Length - game.GameDirectory.Length;
        var mapped = Installation.Open(game.GameDirectory, @"Z:\海🌊".PadRight(overBudget - pendingSuffix, 'x'));
        var reopened = ControlClient.Open(mapped);
        Check(reopened.ControllerId == client.ControllerId, "A mapped Proton path selected a different controller.");
        WriteSnapshot(mapped, Guid.NewGuid());
        await RejectMutationAsync(mapped, reopened, "path_budget_exceeded");
        Check(reopened.PendingRequests().Count == 0, "An over-budget pending request was created.");
    }

    /// <summary>Requires a classified failure before any mutating request reaches the shared slot.</summary>
    private static async Task RejectMutationAsync(Installation game, ControlClient client, string? code = null)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await client.SendAsync(await client.ReadSnapshotAsync(stop.Token), "start", cancellationToken: stop.Token);
        Check(result.Publication == Publication.Unpublished && result.Outcome == "failed" &&
            result.ReasonCode != null && result.ReasonCode != "user_interrupted" && (code == null || result.ReasonCode == code) &&
            !File.Exists(Slot(game)), $"Unsafe storage did not refuse the mutation before publication ({result.ReasonCode}).");
    }

    /// <summary>Requires invalid persistent storage to fail with a client diagnostic.</summary>
    private static void RejectOpen(Installation game, string name, string? code = null)
    {
        try { ControlClient.Open(game, name); }
        catch (ClientException error) when (code == null || error.Code == code) { return; }
        throw new InvalidOperationException("Opened unsafe controller storage.");
    }

    /// <summary>Withholds a mutation reply after checking its pending record is already on disk.</summary>
    private static async Task<Guid> LeavePendingAsync(Installation game, ControlClient client, string name)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var work = client.SendAsync(await client.ReadSnapshotAsync(stop.Token), "start", cancellationToken: stop.Token);
        JsonObject request;
        Guid id;
        string record;
        try
        {
            request = await ReadRequestAsync(game, work, stop.Token);
            id = request["request_guid"]!.GetValue<Guid>();
            record = Path.Combine(Pending(game, name), id + ".json");
            Check(File.Exists(record), "A mutation reached the slot before its pending record appeared.");
        }
        finally
        {
            await stop.CancelAsync();
            await ((Task)work).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        var result = await work;
        Check(request["controller_guid"]!.GetValue<Guid>() == client.ControllerId && result.Publication == Publication.Published &&
            result.RecoveryRequired && File.Exists(record),
            "The published mutation did not retain a pending record for its controller.");
        WriteSnapshot(game, request["session_guid"]!.GetValue<Guid>(), request["sequence"]!.GetValue<long>() + 1);
        File.Delete(Slot(game));
        return id;
    }

    /// <summary>Answers a fresh Status or Capabilities request while controller storage is absent or obstructed.</summary>
    private static async Task ObserveAsync(Installation game, ControlClient client, bool capabilities = false)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var snapshot = await client.ReadSnapshotAsync(stop.Token);
        var work = client.ObserveAsync(snapshot, capabilities, cancellationToken: stop.Token);
        try
        {
            var request = await ReadRequestAsync(game, work, stop.Token);
            var next = Snapshot(snapshot.SessionId, snapshot.NextSequence + 1);
            var reply = Reply(request);
            reply["state_revision"] = next["state_revision"]!.DeepClone();
            reply["result"] = next;
            File.Delete(Slot(game));
            string response = Path.Combine(game.ControlDirectory, "Responses", request["request_guid"]!.GetValue<Guid>() + ".json");
            string stage = response + ".tmp";
            File.WriteAllText(stage, reply.ToJsonString());
            File.Move(stage, response);
            Check((await work).Verified && request["command"]!.GetValue<string>() == (capabilities ? "capabilities" : "status"),
                "Controller storage failure prevented a fresh observation.");
            WriteSnapshot(game, snapshot.SessionId, snapshot.NextSequence + 1);
        }
        finally
        {
            await stop.CancelAsync();
            await ((Task)work).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Reads the complete request after the client publishes its shared slot.</summary>
    private static async Task<JsonObject> ReadRequestAsync(Installation game, Task<Exchange> work, CancellationToken stop)
    {
        string slot = Slot(game);
        while (!File.Exists(slot) && !work.IsCompleted) await Task.Delay(10, stop);
        Check(File.Exists(slot), "The expected request did not reach the shared slot.");
        return JsonNode.Parse(File.ReadAllText(slot))!.AsObject();
    }

    /// <summary>Sets the simulated session and its next sequence between calls.</summary>
    private static void WriteSnapshot(Installation game, Guid session, long sequence = 1) =>
        File.WriteAllText(Path.Combine(game.ControlDirectory, "session.json"), Snapshot(session, sequence).ToJsonString());

    /// <summary>Locates the shared wire slot.</summary>
    private static string Slot(Installation game) => Path.Combine(game.ControlDirectory, "request.json");

    /// <summary>Locates all controller directories below the installation.</summary>
    private static string Controllers(Installation game) => Path.Combine(game.ClientDirectory, "Controllers");

    /// <summary>Locates the files owned by the selected workflow.</summary>
    private static string Controller(Installation game, string name) => Path.Combine(Controllers(game), name);

    /// <summary>Locates the published workflow identity.</summary>
    private static string Identity(Installation game, string name) => Path.Combine(Controller(game, name), "controller.json");

    /// <summary>Locates the workflow's pending recovery records.</summary>
    private static string Pending(Installation game, string name) => Path.Combine(Controller(game, name), "Pending");
}
