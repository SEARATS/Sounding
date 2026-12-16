using System;
using System.Threading.Tasks;

namespace Sounding
{
    // One in-flight publication and one latest snapshot. Only the game thread updates recorder state and logs.
    internal sealed class ExternalControl : IDisposable
    {
        private readonly ControlDirectory directory;
        private readonly ControlSettings settings;
        private readonly string keel, game, unity;
        private readonly Action<string> info, warn;
        private Task<ControlResult>? worker;
        private ControlSnapshot? current;
        private bool dirty, stopped;
        private int failures;
        private double retryAt;

        internal string? Notice { get; private set; }
        internal int Attempts { get; private set; }

        internal ExternalControl(string root, ControlSettings settings, string keel, string game, string unity,
            Action<string> info, Action<string> warn)
        {
            directory = new ControlDirectory(root);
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
            if (current == null || !current.Matches(session))
            {
                current = new ControlSnapshot(session, checked((current?.Revision ?? 0) + 1));
                dirty = true;
            }
            if (worker != null || !dirty || now < retryAt) return;
            dirty = false;
            Attempts++;
            var snapshot = current;
            worker = Task.Run(() => directory.Publish(snapshot.Encode(settings, keel, game, unity)));
        }

        // Tick calls this only for finished work. Orderly teardown joins before retiring the owned file.
        internal void Complete(double now)
        {
            if (worker == null) return;
            ControlResult result;
            try { result = worker.GetAwaiter().GetResult(); }
            catch (Exception error)
            {
                warn($"External Control publication failed ({error.GetBaseException().GetType().Name}).");
                result = ControlResult.Inaccessible;
            }
            finally { worker = null; }

            if (result == ControlResult.Published)
            {
                if (failures > 0) info($"Sounding External Control snapshot recovered after {failures} failed attempts.");
                else if (Attempts == 1) info("Sounding External Control snapshot published. Commands are unavailable in this build.");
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
