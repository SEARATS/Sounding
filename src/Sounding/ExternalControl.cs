using System;
using System.IO;
using System.Threading.Tasks;

namespace Sounding
{
    // A single file worker serializes intake, snapshot replacement, slot release, and replies.
    // No recorder or Unity object crosses that boundary.
    internal sealed class ExternalControl : IDisposable
    {
        private readonly ControlDirectory directory;
        private readonly ControlSettings settings;
        private readonly string keel, game, unity;
        private readonly Action<string> info, warn;
        private Task<ControlResult>? worker;
        private readonly RecorderCommands commands;
        private readonly Func<DateTimeOffset> clock;
        private ControlRequest? incoming;
        private RecorderCommands.Admission? admitting, accepted;
        private ControlReply? outgoing;
        private bool occupied, publishing, lostSlot, replyFailed;
        private string? slotNotice, previousNotice;
        private double pollAt, maintainAt;
        internal int Polls { get; private set; }
        private bool dirty, stopped, ready;
        private int failures;
        private double retryAt;

        internal string? Notice { get; private set; }
        internal int Attempts { get; private set; }

        internal ExternalControl(string root, ControlSettings settings, string keel, string game, string unity,
            Action<string> info, Action<string> warn, CaptureWriter? writer = null, Func<DateTimeOffset>? clock = null)
        {
            directory = new ControlDirectory(root);
            this.clock = clock ?? (() => DateTimeOffset.Now);
            commands = new RecorderCommands(root, writer ?? new CaptureWriter(), this.clock);
            this.settings = settings;
            this.keel = keel;
            this.game = game;
            this.unity = unity;
            this.info = info;
            this.warn = warn;
        }

        internal void Tick(CaptureSession session, double now)
        {
            if (!settings.Enabled || stopped) return;
            if (worker?.IsCompleted == true) Complete(now);
            if (stopped) return;
            dirty |= commands.Observe(session);
            if (worker != null || now < retryAt) return;

            if (incoming != null)
            {
                var before = commands.Next;
                admitting = commands.Admit(incoming, session, occupied);
                incoming = null;
                dirty |= before != commands.Next;
                if (admitting.Collision)
                    WarnOnce("External Control request conflict. Preserve the original response and check the request GUID.");
            }
            if (accepted != null)
            {
                outgoing = accepted.Execute ? commands.Apply(accepted.Request, session) : accepted.Reply;
                dirty |= accepted.Execute && !accepted.Request.Observer;
                accepted = null;
            }
            if (outgoing == null && admitting == null)
            {
                var before = commands.Current;
                outgoing = commands.PollPublication(session);
                // A Stop draining a checkpoint can enter Writing before its reply is ready.
                dirty |= outgoing != null || before != commands.Current;
            }
            if (dirty || admitting != null || outgoing != null)
            {
                ControlSnapshot? snapshot = null;
                if (dirty)
                {
                    dirty = false;
                    Attempts++;
                    snapshot = new ControlSnapshot(session, commands.Current.Revision);
                }
                publishing = true;
                Schedule(snapshot, commands.Next, commands.Pending, commands.Last, admitting?.Request, outgoing, now);
            }
            else if (now >= pollAt)
            {
                pollAt = now + settings.Interval / 1000.0;
                Polls++;
                SchedulePoll(commands.Pending?.Request, now);
            }
        }

        private void SchedulePoll(Guid? pending, double now)
        {
            worker = Task.Run(() =>
            {
                Maintain(pending, now);
                incoming = directory.Poll();
                slotNotice = directory.SlotNotice;
                if (incoming != null)
                {
                    try { occupied = directory.ReadReply(incoming.Request) != null; }
                    catch (Exception error) when (IsFileError(error)) { occupied = true; }
                }
                return ControlResult.Published;
            });
        }

        private void Maintain(Guid? pending, double now)
        {
            if (now < maintainAt) return;
            maintainAt = now + 900;
            directory.Maintain(clock(), pending);
        }

        private static bool IsFileError(Exception error) => error is InvalidDataException ||
            error is IOException || error is UnauthorizedAccessException;

        // Retry only the file operation. Each attempt rechecks the destination or slot.
        private static bool TryFile(Action operation)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { operation(); return true; }
                catch (Exception error) when (IsFileError(error))
                {
                    if (error is InvalidDataException || attempt == 2) return false;
                    System.Threading.Thread.Sleep(500 << attempt);
                }
            }
        }

        private void Schedule(ControlSnapshot? snapshot, long next, ControlRequest? pending, ControlReply? last,
            ControlRequest? release, ControlReply? reply, double now)
        {
            worker = Task.Run(() =>
            {
                if (snapshot != null)
                {
                    var result = directory.Publish(snapshot.Encode(settings, keel, game, unity, next, pending, last));
                    if (result != ControlResult.Published) return result;
                }
                if (release != null) lostSlot = !TryFile(() => directory.Release(release));
                if (reply != null)
                {
                    var bytes = reply.Encode(settings, keel, game, unity, next, pending, last);
                    replyFailed = !TryFile(() => directory.Reply(reply.Request.Request, bytes));
                }
                Maintain(pending?.Request, now);
                return ControlResult.Published;
            });
        }

        private void WarnOnce(string message)
        {
            Notice = message;
            if (message != previousNotice) warn(message);
            previousNotice = message;
        }

        // Tick calls this only for finished work. Orderly teardown joins before retiring the owned file.
        internal void Complete(double now)
        {
            if (worker == null) return;
            ControlResult result;
            try { result = worker.GetAwaiter().GetResult(); }
            catch (System.IO.InvalidDataException) { result = ControlResult.Protected; }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
            {
                result = ControlResult.Retry;
            }
            catch (Exception error)
            {
                warn($"External Control worker failed ({error.GetBaseException().GetType().Name}).");
                result = ControlResult.Inaccessible;
            }
            finally { worker = null; }

            if (result == ControlResult.Published)
            {
                if (!publishing)
                {
                    if (slotNotice != null) WarnOnce(slotNotice);
                    else if (Notice == previousNotice) Notice = previousNotice = null;
                    return;
                }
                publishing = false;
                if (lostSlot)
                {
                    commands.Abandon(admitting!.Request);
                    dirty = true;
                    WarnOnce("External Control request changed or became inaccessible. Check the slot and recover before retrying.");
                }
                else accepted = admitting;
                if (replyFailed)
                    WarnOnce("External Control could not save a response. Check Responses and recover the original operation.");
                admitting = null;
                outgoing = null;
                lostSlot = replyFailed = false;
                if (failures > 0) info($"Sounding External Control snapshot recovered after {failures} failed attempts.");
                else if (!ready) info($"Sounding External Control ready for controlled verification. Poll interval {settings.Interval} ms.");
                if (failures > 0 && Notice != previousNotice) Notice = null;
                ready = true;
                failures = 0;
                retryAt = 0;
                return;
            }
            if (result == ControlResult.Retry)
            {
                dirty = true;
                retryAt = now + 5;
                if (++failures > 1) return;
                Notice = "External Control temporarily unavailable. Recording continues. Retrying in five seconds.";
            }
            else
            {
                stopped = true;
                Notice = result switch
                {
                    ControlResult.Busy => "Another Sea Power instance owns External Control. Restart to try again.",
                    ControlResult.Protected => "External Control unavailable. Check path casing and back up session.json before repair. Restart after correcting it.",
                    _ => "External Control unavailable. Check access to Sounding/Control and restart."
                };
            }
            warn(Notice);
        }

        public void Dispose()
        {
            stopped = true;
            try { Complete(0); }
            finally
            {
                try { directory.Dispose(); }
                catch (Exception) { warn("Check Sounding/Control. The previous session snapshot could not be retired."); }
            }
        }
    }
}
