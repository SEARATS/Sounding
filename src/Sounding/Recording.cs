// Sounding · Recording context and marker history
//
// Purpose
//   Share mode names, scenario descriptions, and event order across recording and review.
// Responsibilities
//   Filter titles and merge separately bounded user and automatic events by insertion order.

using System;

namespace Sounding
{
    internal enum RecordingMode { FreezeOnHitch, Continuous }

    internal static class RecordingModes
    {
        /// <summary>Maps a supported recording mode to its stable wire spelling and rejects unknown values.</summary>
        internal static string WireName(this RecordingMode mode) => mode switch
        {
            RecordingMode.FreezeOnHitch => "freeze-on-hitch",
            RecordingMode.Continuous => "continuous",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    internal enum ScenarioKind { Unknown, Disabled, MainMenu, Loading, Scenario, CampaignMission, MissionEditor }

    internal readonly struct ScenarioContext
    {
        internal readonly ScenarioKind Kind;
        internal readonly string? Title;

        /// <summary>Keeps a qualifying title only for scenario and campaign mission contexts.</summary>
        internal ScenarioContext(ScenarioKind kind, string? title = null, bool fromArchive = false)
        {
            Kind = kind;
            Title = (kind == ScenarioKind.Scenario || kind == ScenarioKind.CampaignMission) &&
                SafeTitle(title, fromArchive) ? title : null;
        }

        private static readonly string user = Environment.UserName;
        private static readonly string machine = Environment.MachineName;
        /// <summary>Checks length, controls, and path patterns, and screens live titles for local account and machine names.</summary>
        internal static bool SafeTitle(string? value, bool fromArchive = false)
        {
            if (string.IsNullOrWhiteSpace(value) || value!.Length > 128 ||
                value.Contains('\\') || value.StartsWith("/", StringComparison.Ordinal) ||
                value.Contains(":/") || value.Contains(" /")) return false;
            // The reader's machine and account are unrelated to the recording host.
            if (!fromArchive && (user.Length > 0 && value.IndexOf(user, StringComparison.OrdinalIgnoreCase) >= 0 ||
                machine.Length > 0 && value.IndexOf(machine, StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            foreach (char c in value) if (char.IsControl(c)) return false;
            return true;
        }

        internal bool Confirmed => Kind != ScenarioKind.Unknown && Kind != ScenarioKind.Disabled;
        internal string Status => Confirmed ? "detected" : Kind == ScenarioKind.Disabled ? "disabled" : "unknown";
        internal string Context => Kind switch
        {
            ScenarioKind.MainMenu => "main_menu",
            ScenarioKind.Loading => "loading",
            ScenarioKind.Scenario => "scenario",
            ScenarioKind.CampaignMission => "campaign_mission",
            ScenarioKind.MissionEditor => "mission_editor",
            _ => "unknown"
        };
        internal string Display => Title ?? (Kind switch
        {
            ScenarioKind.MainMenu => "Main menu",
            ScenarioKind.Loading => "Loading",
            ScenarioKind.Scenario => "Scenario",
            ScenarioKind.CampaignMission => "Campaign mission",
            ScenarioKind.MissionEditor => "Mission editor",
            ScenarioKind.Disabled => "Detection disabled",
            _ => "Unknown"
        });
    }

    // Keep user and automatic losses independent. Monotonic insertion order resolves ties
    // between events at the same tick. Reading the merged timeline needs no copy or sort.
    internal sealed class MarkerHistory : IHistoryView<CaptureMarker>
    {
        internal const int Capacity = 512;
        internal readonly HistoryRing<CaptureMarker> Automatic = new HistoryRing<CaptureMarker>(Capacity);
        internal IHistoryView<CaptureMarker> User => user;
        private readonly HistoryRing<CaptureMarker> user = new HistoryRing<CaptureMarker>(Capacity);
        public int Count => user.Count + Automatic.Count;
        public long Overwritten => user.Overwritten + Automatic.Overwritten;

        /// <summary>Routes manual and external markers to their own retention budget.</summary>
        internal void Append(CaptureMarker marker)
        {
            var target = marker.Kind == MarkerKind.Manual || marker.Kind == MarkerKind.External ? user : Automatic;
            target.Append(marker);
        }

        public CaptureMarker this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
                // Partition the preceding events between the two ordered rings.
                int lo = Math.Max(0, index - Automatic.Count), hi = Math.Min(index, user.Count);
                while (lo < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (user[mid].Order < Automatic[index - mid - 1].Order) lo = mid + 1;
                    else hi = mid;
                }
                int other = index - lo;
                return lo < user.Count && (other == Automatic.Count || user[lo].Order < Automatic[other].Order)
                    ? user[lo] : Automatic[other];
            }
        }
    }
}
