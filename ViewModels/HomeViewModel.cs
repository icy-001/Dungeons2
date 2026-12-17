using CommunityToolkit.Mvvm.ComponentModel;
using System.ComponentModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows.Data;

namespace Dungeons2.ViewModels
{
    public partial class HomeViewModel : ObservableObject
    {
        private const int GoalRoomCount = 50;
        private readonly RoomOpeningOdds?[] _themeOdds = new RoomOpeningOdds?[FloorThemes.Names.Count];

        public HomeViewModel()
        {
            LiveRoomTicksView = CollectionViewSource.GetDefaultView(DungeonStore.RoomTicks);
            LiveRoomTicksView.Filter = item => ((RoomSplit)item).Ticks > 0;
            CollectionChangedEventManager.AddHandler(DungeonStore.FloorHistory, OnFloorHistoryChanged);
            string savedGoal = Settings.Instance.FloorTimeGoal;
            if (ParseTargetSeconds(savedGoal) is not null)
                FloorTimeGoal = savedGoal;
        }

        public ICollectionView LiveRoomTicksView { get; }

        public static DungeonStore DungeonStore => DungeonStore.Instance;
        public IReadOnlyList<string> Themes => FloorThemes.Names;

        [ObservableProperty] public partial string FloorStatus { get; private set; } = "Open the in-game map to start tracking.";
        [ObservableProperty] public partial string ElapsedTime { get; private set; } = "—";
        [ObservableProperty] public partial string RoomsOpened { get; private set; } = "—";
        [ObservableProperty] public partial string RoomPace { get; private set; } = "—";
        [ObservableProperty] public partial string PaceTarget { get; private set; } = "";
        [ObservableProperty] public partial string DeadEnds { get; private set; } = "—";
        [ObservableProperty] public partial string CurrentRoomTicks { get; private set; } = "—";
        [ObservableProperty] public partial string LastRoomSplit { get; private set; } = "—";
        [ObservableProperty] public partial string FloorTimeGoal { get; set; } = Settings.DefaultFloorTimeGoal;
        [ObservableProperty] public partial string RequiredPace { get; private set; } = "—";
        [ObservableProperty] public partial string RequiredPaceDetail { get; private set; } = "Start a floor to calculate the pace.";
        [ObservableProperty] public partial int SelectedPaceThemeIndex { get; set; }
        [ObservableProperty] public partial string GoalProbability { get; private set; } = "—";
        [ObservableProperty] public partial string GoalProbabilityDetail { get; private set; } = "Start a floor to estimate.";

        partial void OnFloorTimeGoalChanged(string value)
        {
            if (ParseTargetSeconds(value) is not null)
                Settings.Instance.FloorTimeGoal = value.Trim();
            RefreshLiveMetrics();
        }
        partial void OnSelectedPaceThemeIndexChanged(int value) => RefreshLiveMetrics();

        private void OnFloorHistoryChanged(object? sender, NotifyCollectionChangedEventArgs e) => Array.Clear(_themeOdds);

        internal void RefreshLiveMetrics()
        {
            var store = DungeonStore;
            bool active = store.IsActive;
            bool mapAvailable = store.IsMapFound;
            FloorStatus = !active ? "Open the in-game map to start tracking."
                : !mapAvailable ? "Map unavailable · showing last tracked progress"
                : store.IsPartial ? "Partial floor · tracking started mid-floor"
                : "Tracking the current floor";

            var elapsed = (mapAvailable ? DateTimeOffset.Now : store.LastActiveTime) - store.FloorStartTime;
            ElapsedTime = active && elapsed >= TimeSpan.Zero
                ? $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}"
                : "—";
            RoomsOpened = active ? store.RoomCount.ToString() : "—";
            DeadEnds = active ? store.Map.DeadEndCount().ToString() : "—";
            RoomPace = active && elapsed.TotalSeconds > 2 && store.RoomCount > 0
                ? DungeonStore.CalculateLiveRpm(store.RoomCount, elapsed.TotalMinutes).ToString("F1")
                : "—";

            int players = store.Map.PlayerCount;
            double[] targets = Settings.Instance.AverageRpms;
            PaceTarget = active && players > 0 && players <= targets.Length && targets[players - 1] > 0
                ? $"Target {targets[players - 1]:F1} · {FloorData.GetPartySizeLabel(players)}"
                : "";

            CurrentRoomTicks = active && mapAvailable && store.RoomCount > 0
                ? $"{Math.Ceiling(store.RoomStopwatch.Elapsed.TotalMilliseconds / 600)}t"
                : "—";
            int lastTicks = active ? store.RoomTicks.LastOrDefault(split => split.Row >= 0 && split.Ticks > 0).Ticks : 0;
            LastRoomSplit = lastTicks > 0 ? $"{lastTicks}t" : "—";

            long? targetSeconds = ParseTargetSeconds(FloorTimeGoal);
            (RequiredPace, RequiredPaceDetail) = CalculateRequiredPace(targetSeconds, active, mapAvailable, store.RoomCount, elapsed);
            (GoalProbability, GoalProbabilityDetail) = CalculateGoalProbability(targetSeconds, store, elapsed);
        }

        private static long? ParseTargetSeconds(string target)
        {
            ReadOnlySpan<char> input = target.AsSpan().Trim();
            int separator = input.IndexOf(':');
            if (separator < 1 || input.Length - separator != 3 ||
                !int.TryParse(input[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) ||
                !int.TryParse(input[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) ||
                seconds >= 60 || (minutes == 0 && seconds == 0))
                return null;

            return minutes * 60L + seconds;
        }

        private static (string Pace, string Detail) CalculateRequiredPace(
            long? targetSeconds, bool active, bool mapAvailable, int roomsOpened, TimeSpan elapsed)
        {
            if (targetSeconds is null)
                return ("—", "Enter a target time in m:ss, such as 6:00.");

            if (!active)
                return ("—", "Start a floor to calculate the pace.");
            if (roomsOpened >= GoalRoomCount)
                return ("0.0", "50 rooms opened.");
            if (!mapAvailable || elapsed < TimeSpan.Zero)
                return ("—", "Waiting for the in-game map.");

            int remainingRooms = GoalRoomCount - roomsOpened;
            double remainingSeconds = targetSeconds.Value - elapsed.TotalSeconds;
            if (remainingSeconds <= 0)
                return ("—", $"Target time passed · {remainingRooms} rooms remaining.");

            string roomLabel = remainingRooms == 1 ? "room" : "rooms";
            long displaySeconds = (long)Math.Ceiling(remainingSeconds);
            return ($"{remainingRooms * 60 / remainingSeconds:N1}",
                $"{remainingRooms} {roomLabel} remaining · {displaySeconds / 60}:{displaySeconds % 60:00} left");
        }

        private (string Probability, string Detail) CalculateGoalProbability(long? targetSeconds, DungeonStore store, TimeSpan elapsed)
        {
            if (targetSeconds is null)
                return ("—", "Enter a valid target time.");
            if (!store.IsActive)
                return ("—", "Start a floor to estimate.");
            if (store.Map.PlayerCount > 1)
                return ("—", "Probability is available for solo floors only.");
            if (store.RoomCount >= GoalRoomCount)
                return ("—", "50 rooms opened.");
            if (!store.IsMapFound || store.RoomCount == 0 || elapsed < TimeSpan.Zero)
                return ("—", "Waiting for the in-game map.");

            TimeSpan timeLeft = TimeSpan.FromSeconds(targetSeconds.Value) - elapsed;
            if (timeLeft <= TimeSpan.Zero)
                return ("0%", "Target time passed.");

            int theme = SelectedPaceThemeIndex;
            if (theme < 0 || theme >= Themes.Count)
                return ("—", "Select a theme.");

            // A complete floor starts with an untimed base room and may end with
            // a separate completion-screen split. Neither is a room opening.
            var odds = _themeOdds[theme] ??= new RoomOpeningOdds(store.FloorHistory
                .Where(floor => FloorThemes.GetEligibleThemeIndex(floor) == theme)
                .SelectMany(floor => floor.RoomTicks.Skip(floor.RoomTicks.FirstOrDefault().Ticks == 0 ? 1 : 0))
                .Where(split => split.Row >= 0 && split.Col >= 0 && split.Ticks >= 0)
                .Select(split => split.Ticks));
            if (odds.SampleCount == 0)
                return ("—", "No eligible room samples for this theme.");

            var chance = odds.Estimate(GoalRoomCount - store.RoomCount, timeLeft, store.RoomStopwatch.Elapsed);
            if (!chance.HasValue)
                return ("—", "Estimate unavailable for this room or target.");
            string display = chance.Value switch
            {
                > 0 and < 0.001 => "<0.1%",
                > 0.999 and < 1 => ">99.9%",
                _ => chance.Value.ToString("P1")
            };
            string sampleLabel = odds.SampleCount == 1 ? "sample" : "samples";
            return (display, $"{odds.SampleCount:N0} historical room {sampleLabel}");
        }
    }
}
