using CommunityToolkit.Mvvm.ComponentModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;

namespace Dungeons2.ViewModels
{
    public partial class HomeViewModel : ObservableObject
    {
        private const int GoalRoomCount = 50;

        public HomeViewModel()
        {
            LiveRoomTicksView = CollectionViewSource.GetDefaultView(DungeonStore.RoomTicks);
            LiveRoomTicksView.Filter = item => ((RoomSplit)item).Ticks > 0;
        }

        public ICollectionView LiveRoomTicksView { get; }

        public static DungeonStore DungeonStore => DungeonStore.Instance;

        [ObservableProperty] public partial string FloorStatus { get; private set; } = "Open the in-game map to start tracking.";
        [ObservableProperty] public partial string ElapsedTime { get; private set; } = "—";
        [ObservableProperty] public partial string RoomsOpened { get; private set; } = "—";
        [ObservableProperty] public partial string RoomPace { get; private set; } = "—";
        [ObservableProperty] public partial string PaceTarget { get; private set; } = "";
        [ObservableProperty] public partial string DeadEnds { get; private set; } = "—";
        [ObservableProperty] public partial string CurrentRoomTicks { get; private set; } = "—";
        [ObservableProperty] public partial string LastRoomSplit { get; private set; } = "—";
        [ObservableProperty] public partial string FloorTimeGoal { get; set; } = "6:00";
        [ObservableProperty] public partial string RequiredPace { get; private set; } = "—";
        [ObservableProperty] public partial string RequiredPaceDetail { get; private set; } = "Start a floor to calculate the pace.";

        partial void OnFloorTimeGoalChanged(string value) => RefreshLiveMetrics();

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

            (RequiredPace, RequiredPaceDetail) = CalculateRequiredPace(FloorTimeGoal,
                active, mapAvailable, store.RoomCount, elapsed);
        }

        internal static (string Pace, string Detail) CalculateRequiredPace(
            string target, bool active, bool mapAvailable, int roomsOpened, TimeSpan elapsed)
        {
            ReadOnlySpan<char> input = target.AsSpan().Trim();
            int separator = input.IndexOf(':');
            if (separator < 1 || input.Length - separator != 3 ||
                !int.TryParse(input[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) ||
                !int.TryParse(input[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) ||
                seconds >= 60 || (minutes == 0 && seconds == 0))
                return ("—", "Enter a target time in m:ss, such as 6:00.");

            if (!active)
                return ("—", "Start a floor to calculate the pace.");
            if (roomsOpened >= GoalRoomCount)
                return ("0.0", "50 rooms opened.");
            if (!mapAvailable || elapsed < TimeSpan.Zero)
                return ("—", "Waiting for the in-game map.");

            int remainingRooms = GoalRoomCount - roomsOpened;
            double remainingSeconds = minutes * 60.0 + seconds - elapsed.TotalSeconds;
            if (remainingSeconds <= 0)
                return ("—", $"Target time passed · {remainingRooms} rooms remaining.");

            string roomLabel = remainingRooms == 1 ? "room" : "rooms";
            long displaySeconds = (long)Math.Ceiling(remainingSeconds);
            return ($"{remainingRooms * 60 / remainingSeconds:N1}",
                $"{remainingRooms} {roomLabel} remaining · {displaySeconds / 60}:{displaySeconds % 60:00} left");
        }
    }
}
