// Sounding · Cross-process controller recovery fixtures
//
// Purpose
//   Verify that one client process owns a pending request at a time.
// Responsibilities
//   Race submission and recovery, preserve evidence during contention, and verify
//   lock release after both forced termination and normal exit.
// Design reference
//   Sections 67 and 144 of the development specification.

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Client.Tests;

internal static class ControllerRaceFixture
{
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ContentionTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Exercises persistent request locks through three real client processes and a scripted peer.</summary>
    internal static async Task RunAsync(string root)
    {
        var game = Game(root);
        var files = new ControlFiles(game);
        var client = ControlClient.Open(game);
        var session = Guid.NewGuid();
        var capture = Guid.NewGuid();
        string slot = Path.Combine(game.ControlDirectory, "request.json");
        string pending = Path.Combine(game.ClientDirectory, "Controllers", "default", "Pending");

        void PublishSequence(long sequence) =>
            Publish(files.SessionPath, Snapshot(session, sequence, capture: capture, controller: client.ControllerId, state: "armed"));

        PublishSequence(42);
        var original = await InterruptSubmissionAsync(game, client, slot, pending);
        Guid originalId = Id(original);
        string record = PendingPath(pending, originalId);
        byte[] evidence = File.ReadAllBytes(record);
        string originalResponse = files.Response(originalId);
        var originalReply = Reply(original);
        originalReply["recorder_state"] = "armed";
        PublishSequence(43);
        Accept(slot, original);

        using var recovery = StartChild(game, "recover", originalId.ToString("D"));
        try
        {
            var lookup = await ReadRequestAsync(slot, recovery);
            Check(lookup["command"]!.GetValue<string>() == "recover" && Id(lookup) != originalId &&
                lookup["sequence"]!.GetValue<long>() == 43 &&
                lookup["controller_guid"]!.GetValue<Guid>() == client.ControllerId &&
                lookup["original_request"]!["request_guid"]!.GetValue<Guid>() == originalId,
                "Recovery after the submitter exited did not publish a fresh lookup for the original request.");
            PublishSequence(44);
            Accept(slot, lookup);

            // The holder is waiting for its own lookup response. The original reply tests
            // whether a competing recovery touches evidence before acquiring the lock.
            Publish(originalResponse, originalReply);
            byte[] replyEvidence = File.ReadAllBytes(originalResponse);
            await CheckContendedAsync(client, originalId);
            Check(File.ReadAllBytes(record).AsSpan().SequenceEqual(evidence) &&
                File.ReadAllBytes(originalResponse).AsSpan().SequenceEqual(replyEvidence) &&
                !File.Exists(slot), "Competing recovery changed the evidence or published another lookup.");
            File.Delete(originalResponse);

            Check((await client.ReadSnapshotAsync()).NextSequence == 44,
                "A recovery holder blocked a read-only snapshot.");
            await CompleteIndependentMarkAsync(game, client, slot, originalId, PublishSequence);

            var lookupReply = Reply(lookup, "unconfirmed", "insufficient_evidence");
            lookupReply["original_request"] = lookup["original_request"]!.DeepClone();
            lookupReply["original_result"] = null;
            lookupReply["recovery_source"] = "none";
            Publish(files.Response(Id(lookup)), lookupReply);
            await CheckExitAsync(recovery);
            Check(File.ReadAllBytes(record).AsSpan().SequenceEqual(evidence) && client.PendingRequests().Single() == originalId,
                "The unresolved lookup changed or retired the original pending record.");
        }
        finally { await StopAsync(recovery); }

        Publish(originalResponse, originalReply);
        using var stop = new CancellationTokenSource(StepTimeout);
        var resolved = await client.RecoverAsync(originalId, ResponseTimeout, stop.Token).WaitAsync(StepTimeout);
        Check(resolved.Outcome == "succeeded" && resolved.Source == "response_file" &&
            !File.Exists(originalResponse) && !File.Exists(record) && client.PendingRequests().Count == 0 && !File.Exists(slot),
            "Recovery after normal exit did not consume the original reply and retire its record without a lookup.");
    }

    /// <summary>Checks contention before the first Mark reaches the slot, then kills its publisher.</summary>
    private static async Task<JsonObject> InterruptSubmissionAsync(Installation game, ControlClient client, string slot, string pending)
    {
        const string occupied = "Fixture occupied slot";
        File.WriteAllText(slot, occupied);
        using var submitter = StartChild(game, "mark");
        try
        {
            await WaitForAsync(submitter, () => client.PendingRequests().Count > 0, "the saved Mark");
            Guid id = client.PendingRequests().Single();
            string path = PendingPath(pending, id);
            byte[] saved = File.ReadAllBytes(path);
            await CheckContendedAsync(client, id);
            Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved) && File.ReadAllText(slot) == occupied,
                "Recovery changed the prepared Mark or the occupied slot.");

            File.Delete(slot);
            var request = await ReadRequestAsync(slot, submitter);
            Check(Id(request) == id && request["command"]!.GetValue<string>() == "mark" &&
                request["controller_guid"]!.GetValue<Guid>() == client.ControllerId,
                "Submission changed the identity saved under the request lock.");
            Check(!submitter.HasExited, "The Mark submitter exited before the forced termination.");
            return request;
        }
        finally { await StopAsync(submitter); }
    }

    /// <summary>Completes an unrelated mutation on the same controller while recovery owns the original lock.</summary>
    private static async Task CompleteIndependentMarkAsync(Installation game, ControlClient client, string slot, Guid original,
        Action<long> publishSequence)
    {
        using var worker = StartChild(game, "mark");
        try
        {
            var mark = await ReadRequestAsync(slot, worker);
            Check(mark["command"]!.GetValue<string>() == "mark" && Id(mark) != original &&
                mark["sequence"]!.GetValue<long>() == 44 && mark["controller_guid"]!.GetValue<Guid>() == client.ControllerId,
                "Recovery prevented an independent Mark from using the same controller and next sequence.");
            publishSequence(45);
            Accept(slot, mark);
            var response = Reply(mark);
            response["recorder_state"] = "armed";
            Publish(new ControlFiles(game).Response(Id(mark)), response);
            await CheckExitAsync(worker);
        }
        finally { await StopAsync(worker); }
    }

    /// <summary>Runs one holder operation in the test runner's child process.</summary>
    internal static async Task ChildAsync(string[] args)
    {
        if (args is [var game, "mark"])
        {
            var client = ControlClient.Open(Installation.Open(game));
            var parameters = JsonSerializer.SerializeToElement(new { label = "Controller lock fixture" });
            var exchange = await client.SendAsync(await client.ReadSnapshotAsync(), "mark", parameters, responseTimeout: ResponseTimeout);
            Check(exchange.Verified && exchange.Outcome == "succeeded", "Child Mark did not receive its matching response.");
        }
        else if (args is [var installation, "recover", var id])
        {
            var client = ControlClient.Open(Installation.Open(installation));
            var result = await client.RecoverAsync(Guid.Parse(id), ResponseTimeout);
            Check(result.Outcome == "unconfirmed" && result.ReasonCode == "insufficient_evidence" && result.Source == "none",
                "Child recovery did not report the peer's unresolved original outcome.");
        }
        else throw new ArgumentException("Unexpected controller lock child arguments.");
    }

    /// <summary>Requires contention to return with guidance before either communication deadline.</summary>
    private static async Task CheckContendedAsync(ControlClient client, Guid id)
    {
        using var stop = new CancellationTokenSource(ContentionTimeout);
        var result = await client.RecoverAsync(id, ResponseTimeout, stop.Token).WaitAsync(StepTimeout);
        Check(!stop.IsCancellationRequested && result.Outcome == "unconfirmed" && result.ReasonCode == "request_in_use" &&
            !string.IsNullOrWhiteSpace(result.Guidance), "Competing recovery did not immediately report lock contention with guidance.");
    }

    /// <summary>Launches the current fixture assembly with the .NET host on either native platform.</summary>
    private static Process StartChild(Installation game, params string[] args)
    {
        string? executable = Environment.ProcessPath;
        bool hosted = Path.GetFileNameWithoutExtension(executable) == "dotnet";
        var info = new ProcessStartInfo(executable ?? "dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (hosted || executable == null) info.ArgumentList.Add(typeof(ControllerRaceFixture).Assembly.Location);
        info.ArgumentList.Add("--lock-child");
        info.ArgumentList.Add(game.GameDirectory);
        foreach (string arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new InvalidOperationException("Unable to start the controller lock child.");
    }

    /// <summary>Confirms that the child received and validated the response intended for it.</summary>
    private static async Task CheckExitAsync(Process child)
    {
        await child.WaitForExitAsync().WaitAsync(StepTimeout);
        Check(child.ExitCode == 0, $"Controller lock child exited with code {child.ExitCode}.");
    }

    /// <summary>Terminates and reaps only this fixture's still-running child, including on assertion failure.</summary>
    private static async Task StopAsync(Process child)
    {
        if (child.HasExited) return;
        try { child.Kill(); }
        catch (Exception error) when ((error is InvalidOperationException or Win32Exception) && child.HasExited) { }
        await child.WaitForExitAsync().WaitAsync(StepTimeout);
    }

    /// <summary>Waits for a synchronization file without hiding a child failure or parser error.</summary>
    private static async Task WaitForAsync(Process child, Func<bool> ready, string description)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (child.HasExited)
                throw new InvalidOperationException($"Lock child exited with code {child.ExitCode} before publishing {description}.");
            Check(timer.Elapsed < StepTimeout, $"Lock child did not publish {description} in time.");
            await Task.Delay(10);
        }
    }

    /// <summary>Waits for the child's atomic rename before parsing the shared request slot.</summary>
    private static async Task<JsonObject> ReadRequestAsync(string slot, Process child)
    {
        await WaitForAsync(child, () => File.Exists(slot), "a request");
        return ReadRequest(slot);
    }

    /// <summary>Reads one complete request generation installed by a child.</summary>
    private static JsonObject ReadRequest(string slot) => JsonNode.Parse(File.ReadAllText(slot))!.AsObject();

    /// <summary>Frees the shared slot only after checking that it still holds the accepted request.</summary>
    private static void Accept(string slot, JsonObject request)
    {
        Check(JsonNode.DeepEquals(ReadRequest(slot), request), "The peer's accepted request was replaced in the slot.");
        File.Delete(slot);
    }

    /// <summary>Publishes a complete peer document through a same-directory rename.</summary>
    private static void Publish(string path, JsonObject json)
    {
        string stage = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(stage, json.ToJsonString());
            if (!File.Exists(path)) File.Move(stage, path);
            else
            {
                // Match the recorder when Windows briefly cannot retire a generation under concurrent reads.
                for (int retry = 0; ; retry++)
                {
                    try { File.Replace(stage, path, null); break; }
                    catch (IOException e) when ((e.HResult & 0xffff) == 1175 && retry < 2)
                    {
                        Thread.Sleep(500 << retry);
                    }
                }
            }
        }
        finally { File.Delete(stage); }
    }

    /// <summary>Returns the persistent record whose bytes the contender must preserve.</summary>
    private static string PendingPath(string pending, Guid id) => Path.Combine(pending, $"{id:D}.json");

    /// <summary>Reads the request GUID used for the pending record and matching reply.</summary>
    private static Guid Id(JsonObject request) => request["request_guid"]!.GetValue<Guid>();
}
