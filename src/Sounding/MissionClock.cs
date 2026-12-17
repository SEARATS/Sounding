// Sounding · Mission time
//
// Purpose
//   Read mission time independently of elapsed recording time.
// Responsibilities
//   Detect changes in mission context and gaps in clock availability.

using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace Sounding
{
    // Hash and bind once per enabled session, away from the recording thread.
    internal sealed class MissionBinding
    {
        internal const string QualifiedHash = "5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44";
        internal readonly string? Hash;
        private readonly Func<double>? seconds;
        private readonly Func<float>? compression;
        private readonly Func<bool>? paused;

        /// <summary>Carries identification evidence even when the game accessors could not be bound.</summary>
        private MissionBinding(string? hash, Func<double>? seconds = null, Func<float>? compression = null, Func<bool>? paused = null)
        {
            Hash = hash;
            this.seconds = seconds;
            this.compression = compression;
            this.paused = paused;
        }

        /// <summary>Hashes the loaded scripts file and returns an unbound result if identification fails.</summary>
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

        /// <summary>Binds all three static getters only for the qualified hash and expected signatures.</summary>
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

        /// <summary>Reads mission seconds and requested compression or reports why they are unavailable.</summary>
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

        /// <summary>Subscribes this capture to scene changes while script identification may still be running.</summary>
        internal MissionClock(CaptureSampling sampling, Task<MissionBinding> binding)
        {
            this.binding = binding;
            sampling.Own(this);
            SceneManager.sceneLoaded += Loaded;
            SceneManager.sceneUnloaded += Unloaded;
            SceneManager.activeSceneChanged += ActiveChanged;
            inMission = SceneManager.GetSceneByName("mission").isLoaded;
        }

        /// <summary>Marks a load for the next observed boundary.</summary>
        private void Loaded(Scene scene, LoadSceneMode mode) => SceneChanged();
        /// <summary>Invalidates continuity after a scene unload.</summary>
        private void Unloaded(Scene scene) => SceneChanged();
        /// <summary>Invalidates continuity when the active scene changes.</summary>
        private void ActiveChanged(Scene previousScene, Scene next) => SceneChanged();

        /// <summary>Coalesces scene notifications and waits for evidence of the new mission clock.</summary>
        private void SceneChanged()
        {
            sceneChanged = true;
            awaitingClock = true;
            inMission = SceneManager.GetSceneByName("mission").isLoaded;
        }

        internal string? Hash => binding.Status == TaskStatus.RanToCompletion ? binding.Result.Hash : null;

        /// <summary>Reads without blocking and estimates mission seconds per real second over uninterrupted play.</summary>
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
            // Keep the first playing edge as the baseline until continuity breaks.
            // A single frame delta would amplify quantization of the game clock.
            double? achieved = now > start ? (reading.Seconds - baseline) * frequency / (now - start) : null;
            return new MissionReading(reading.Status, reading.Seconds, reading.Requested, achieved);
        }

        /// <summary>Removes all three scene subscriptions at capture teardown.</summary>
        public void Dispose()
        {
            SceneManager.sceneLoaded -= Loaded;
            SceneManager.sceneUnloaded -= Unloaded;
            SceneManager.activeSceneChanged -= ActiveChanged;
        }
    }
}
