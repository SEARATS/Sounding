using System;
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
        private ControlRequest? incoming, admitting, accepted;
        private ControlReply? refused, outgoing;
        private bool publishing, replying;
        private double pollAt;
        internal int Polls { get; private set; }
        private bool dirty, stopped;
        private int failures;
        private double retryAt;

        internal string? Notice { get; private set; }
        internal int Attempts { get; private set; }

        internal ExternalControl(string root, ControlSettings settings, string keel, string game, string unity,
            Action<string> info, Action<string> warn, CaptureWriter? writer = null)
        {
            directory = new ControlDirectory(root);
            commands = new RecorderCommands(root, writer ?? new CaptureWriter());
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
                admitting = incoming;
                incoming = null;
                refused = commands.Admit(admitting, session);
                dirty = true;
            }
            if (accepted != null)
            {
                outgoing = refused ?? commands.Apply(accepted, session);
                accepted = null;
                refused = null;
                dirty = true;
            }
            if (outgoing == null && admitting == null)
            {
                outgoing = commands.PollPublication(session);
                dirty |= outgoing != null;
            }
            if (dirty)
            {
                dirty = false;
                Attempts++;
                publishing = true;
                replying = outgoing != null;
                // Refresh frame counts only on protocol or recorder transitions.
                Schedule(new ControlSnapshot(session, commands.Current.Revision), commands.Next, commands.Pending,
                    commands.Last, admitting, outgoing);
            }
            else if (now >= pollAt)
            {
                pollAt = now + settings.Interval / 1000.0;
                Polls++;
                worker = Task.Run(Poll);
            }
        }

        private ControlResult Poll()
        {
            incoming = directory.Poll();
            return ControlResult.Published;
        }

        private void Schedule(ControlSnapshot snapshot, long next, ControlRequest? pending, ControlReply? last,
            ControlRequest? release, ControlReply? reply)
        {
            worker = Task.Run(() =>
            {
                var result = directory.Publish(snapshot.Encode(settings, keel, game, unity, next, pending, last));
                if (result != ControlResult.Published) return result;
                if (release != null) directory.Release(release);
                if (reply != null)
                    directory.Reply(reply.Request.Request, reply.Encode(settings, keel, game, unity, next, pending, last));
                return result;
            });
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
                if (!publishing) return;
                publishing = false;
                accepted = admitting;
                admitting = null;
                if (replying) outgoing = null;
                if (failures > 0) info($"Sounding External Control snapshot recovered after {failures} failed attempts.");
                else if (Attempts == 1) info($"Sounding External Control ready for controlled verification. Poll interval {settings.Interval} ms.");
                Notice = null;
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
