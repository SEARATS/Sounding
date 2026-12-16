using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace Sounding
{
    internal enum MissionStatus { Unavailable, Identifying, UnknownBuild, BindingFailed, OutsideMission, ReadFailed, Paused, Playing }

    internal readonly struct MissionReading
    {
        internal MissionReading(MissionStatus status, double? seconds = null, float? requested = null, double? achieved = null,
            bool awaitingClock = false)
        {
            Status = status;
            Seconds = seconds;
            Requested = requested;
            Achieved = achieved;
            AwaitingClock = awaitingClock;
        }

        internal bool AwaitingClock { get; }
        internal MissionStatus Status { get; }
        internal double? Seconds { get; }
        internal float? Requested { get; }
        internal double? Achieved { get; }
    }

    // Hash and bind once per enabled session, away from the recording thread.
    internal sealed class MissionBinding
    {
        internal const string QualifiedHash = "5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44";
        internal readonly string? Hash;
        private readonly Func<double>? seconds;
        private readonly Func<float>? compression;
        private readonly Func<bool>? paused;

        private MissionBinding(string? hash, Func<double>? seconds = null, Func<float>? compression = null, Func<bool>? paused = null)
        {
            Hash = hash;
            this.seconds = seconds;
            this.compression = compression;
            this.paused = paused;
        }

        internal static MissionBinding Identify(Assembly scripts)
        {
            try
            {
                using var file = File.OpenRead(scripts.Location);
                using var sha = SHA256.Create();
                string digest = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                return Bind(digest, scripts.GetType("SeaPower.GameTime"));
            }
            catch (Exception) { return new MissionBinding(null); }
        }

        internal static MissionBinding Bind(string hash, Type? gameTime)
        {
            if (hash != QualifiedHash || gameTime == null) return new MissionBinding(hash);
            try
            {
                Func<T> Getter<T>(string name)
                {
                    var method = gameTime.GetMethod(name, BindingFlags.Public | BindingFlags.Static,
                        null, Type.EmptyTypes, null);
                    if (method == null || method.ReturnType != typeof(T)) throw new MissingMethodException();
                    return (Func<T>)method.CreateDelegate(typeof(Func<T>));
                }
                return new MissionBinding(hash, Getter<double>("get_missionElapsedTime"),
                    Getter<float>("get_TimeCompression"), Getter<bool>("IsPaused"));
            }
            catch (Exception) { return new MissionBinding(hash); }
        }

        internal MissionReading Read(bool inMission)
        {
            if (seconds == null)
                return new MissionReading(Hash != null && Hash != QualifiedHash ? MissionStatus.UnknownBuild : MissionStatus.BindingFailed);
            if (!inMission) return new MissionReading(MissionStatus.OutsideMission);
            try
            {
                double elapsed = seconds();
                float speed = compression!();
                bool stopped = paused!();
                if (double.IsFinite(elapsed) && elapsed >= 0 && float.IsFinite(speed) && speed >= 0)
                    return new MissionReading(stopped ? MissionStatus.Paused : MissionStatus.Playing, elapsed, speed);
            }
            catch (Exception) { }
            return new MissionReading(MissionStatus.ReadFailed);
        }
    }

    internal sealed class MissionClock : IDisposable
    {
        private readonly Task<MissionBinding> binding;
        private MissionStatus previousStatus;
        private float? previousRequested;
        private double? lastValidSeconds;
        private bool inMission, sceneChanged, awaitingClock;
        private double? lastMissionTime;
        private long start;
        private double baseline;
        private bool playing;

        internal MissionClock(CaptureSampling sampling, Task<MissionBinding> binding)
        {
            this.binding = binding;
            sampling.Own(this);
            SceneManager.sceneLoaded += Loaded;
            SceneManager.sceneUnloaded += Unloaded;
            SceneManager.activeSceneChanged += ActiveChanged;
            inMission = SceneManager.GetSceneByName("mission").isLoaded;
        }

        private void Loaded(Scene scene, LoadSceneMode mode) => SceneChanged();
        private void Unloaded(Scene scene) => SceneChanged();
        private void ActiveChanged(Scene previousScene, Scene next) => SceneChanged();

        private void SceneChanged()
        {
            sceneChanged = true;
            awaitingClock = true;
            inMission = SceneManager.GetSceneByName("mission").isLoaded;
        }

        internal string? Hash => binding.Status == TaskStatus.RanToCompletion ? binding.Result.Hash : null;

        internal MissionReading Observe(long now, long frequency, bool gap, out MarkerKind? change)
        {
            var reading = binding.Status == TaskStatus.RanToCompletion ? binding.Result.Read(inMission) :
                new MissionReading(binding.IsCompleted ? MissionStatus.BindingFailed : MissionStatus.Identifying);
            change = null;
            if (sceneChanged) change = MarkerKind.SceneChanged;
            else if (reading.Seconds < lastValidSeconds) change = MarkerKind.ClockReset;
            else if (previousStatus != MissionStatus.Unavailable &&
                (previousStatus != reading.Status || previousRequested != reading.Requested))
                change = MarkerKind.MissionChanged;

            // A failed read breaks the rate baseline, but a rewind is still detectable within the same scene.
            if (sceneChanged || reading.Status != MissionStatus.ReadFailed)
                lastValidSeconds = reading.Seconds;
            sceneChanged = false;
            previousStatus = reading.Status;
            previousRequested = reading.Requested;
            if (gap || change.HasValue) playing = false;
            // The game can carry the previous paused time into the next briefing.
            // Keep its raw value for evidence. Until it changes or play starts, the
            // panel cannot attribute the reading to the newly loaded mission.
            if (reading.Seconds.HasValue)
            {
                if (reading.Status == MissionStatus.Playing || reading.Seconds != lastMissionTime)
                    awaitingClock = false;
                lastMissionTime = reading.Seconds;
                if (awaitingClock) return new MissionReading(reading.Status, reading.Seconds, reading.Requested,
                    awaitingClock: true);
            }
            if (reading.Status != MissionStatus.Playing) return reading;
            if (!playing)
            {
                baseline = reading.Seconds!.Value;
                start = now;
                playing = true;
                return reading;
            }
            double? achieved = now > start ? (reading.Seconds - baseline) * frequency / (now - start) : null;
            return new MissionReading(reading.Status, reading.Seconds, reading.Requested, achieved);
        }

        public void Dispose()
        {
            SceneManager.sceneLoaded -= Loaded;
            SceneManager.sceneUnloaded -= Unloaded;
            SceneManager.activeSceneChanged -= ActiveChanged;
        }
    }
}
