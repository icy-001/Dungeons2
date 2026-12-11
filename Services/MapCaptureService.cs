using System.IO;
using System.Text;

namespace Dungeons2.Services
{
    public class MapCaptureService
    {
        public static MapCaptureService Instance { get; } = new();

        public event Action<FloorData>? OnFloorCompleted;
        public event Action? OnNewFloor;
        public event Action? OnMapChanged;

        private readonly CancellationTokenSource _cts = new();
        private DateTimeOffset _lastProcessedFloorTime = DateTimeOffset.MinValue;
        private DateTimeOffset _lastWinterfaceDetectionAttempt = DateTimeOffset.MinValue;
        private int _keybagCaptureCyclesToSkip;

        public IntPtr TargetWindowHandle
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    GameCapture.SetTarget(value);

                    ClearLiveCaptureStatus();
                    DungeonStore.KeyMask = 0;
                    DungeonStore.IsActive = false;
                    _lastWinterfaceDetectionAttempt = DateTimeOffset.MinValue;
                }
            }
        }

        static GameCapture GameCapture => GameCapture.Instance;
        static DungeonStore DungeonStore => DungeonStore.Instance;

        public async void Start()
        {
            using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(50));

            try
            {
                while (await timer.WaitForNextTickAsync(_cts.Token))
                {
                    try
                    {
                        GameCapture.RecoverIfNeeded();
                        DoCapture();
                    }
                    catch (Exception e) when (Dungeons2.GameCapture.IsCaptureError(e))
                    {
                        GameCapture.RequestRecovery(e);
                        ClearLiveCaptureStatus();
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                LogService.Instance.LogError("Error in MapCaptureService.Start: " + e.Message);
                throw;
            }
        }

        void DoCapture()
        {
            using var keybagFrame = GameCapture.CaptureMapKeybag();
            if (keybagFrame.Width == 0 || keybagFrame.Height == 0)
            {
                ClearLiveCaptureStatus();
                return;
            }

            var mapKeybagImage = RawImageView.FromFrame(keybagFrame);
#if DEBUG
            MapHudReader reader = new(mapKeybagImage) { MapKeyMatches = [], KeybagKeyMatches = [] };
#else
            MapHudReader reader = new(mapKeybagImage);
#endif

            bool hasMap = DungeonStore.IsMapFound = reader.HasMap();
            DungeonStore.IsKeybagFound = reader.HasHud();
            if (!hasMap)
            {
#if DEBUG
                ClearKeyDistances();
#endif
                DungeonStore.CurrentKeybag = null;
                bool winterfaceSuccess = TryProcessWinterface(out bool winterfaceFound);

                if (!winterfaceFound && DungeonStore.IsActive &&
                    DateTimeOffset.Now - _lastWinterfaceDetectionAttempt >= TimeSpan.FromSeconds(1))
                {
                    _lastWinterfaceDetectionAttempt = DateTimeOffset.Now;
                    if (AutoCalibrationService.TryAutoDetectWinterface(out int winterfaceX, out int winterfaceY))
                    {
                        Settings.Instance.WinterfaceX = winterfaceX;
                        Settings.Instance.WinterfaceY = winterfaceY;
                        Settings.Instance.Save();
                        LogService.Instance.Log($"Auto-detected winterface at ({winterfaceX}, {winterfaceY}).");
                        winterfaceSuccess = TryProcessWinterface(out _);
                    }
                }

                if (DateTimeOffset.Now - DungeonStore.LastActiveTime > TimeSpan.FromSeconds(6))
                {
                    // Probably out of floor (e.g. left party)
                    if (DungeonStore.IsActive && !winterfaceSuccess)
                    {
                        LogService.Instance.Log("Out of floor or map turned off; resetting.");
                        DungeonStore.KeyMask = 0;
                        DungeonStore.IsActive = false;
                    }
                }
                return;
            }
            if (!DungeonStore.IsActive)
                NewFloor();
            DungeonStore.LastActiveTime = DateTimeOffset.Now;
            var (newMap, newRoomCount) = reader.ReadMap();
            var (mapChanged, newRoomLocations) = DungeonStore.Map.Merge(newMap);

            // The new floor's map can appear before the previous keybag clears.
            // Keep tracking the map while ignoring the first two keybag samples.
            ulong newKeymask = 0;
            ulong? currentKeybag = null;
            if (_keybagCaptureCyclesToSkip > 0)
                _keybagCaptureCyclesToSkip--;
            else if (DungeonStore.IsKeybagFound)
                currentKeybag = newKeymask = reader.ReadKeybag();
            DungeonStore.CurrentKeybag = currentKeybag;
#if DEBUG
            DungeonStore.MapKeyDistances = FormatKeyDistances(reader.MapKeyMatches!);
            DungeonStore.KeybagKeyDistances = currentKeybag.HasValue
                ? FormatKeyDistances(reader.KeybagKeyMatches!)
                : "No keybag capture";
#endif
            ulong keymaskDelta = newKeymask & ~DungeonStore.KeyMask;
            bool changed = mapChanged || keymaskDelta != 0;
            if (newRoomCount > DungeonStore.RoomCount)
            {
                if (DungeonStore.RoomCount == 0)
                {
                    if (newRoomCount == 1)
                        DungeonStore.AddRoomTick(new(DungeonStore.Map.Base.Row, DungeonStore.Map.Base.Col, 0));
                    else
                        DungeonStore.IsPartial = true;
                }
                DungeonStore.RoomCount = newRoomCount;
                int ticks = (int)Math.Round(DungeonStore.RoomStopwatch.Elapsed.TotalMilliseconds / 600);
                if (newRoomCount > 1)
                    foreach (var (i, j) in newRoomLocations)
                    {
                        DungeonStore.AddRoomTick(new(i, j, ticks));
                        LogService.Instance.Log($"Room {DungeonStore.RoomTicks.Count} took {ticks} ticks ({ticks * 0.6:F1} s)");
                        ticks = 0;  // Rooms opened simultaneously are considered to have taken 0 ticks after the first one.
                    }
                DungeonStore.RoomStopwatch.Restart();
            }
            // Since the 2026/7/6 update we can now track key locations in solos accurately.
            if (keymaskDelta != 0 && DungeonStore.Map.PlayerCount == 1 && !DungeonStore.IsPartial)
            {
                var o = DungeonStore.Map.PlayerLocations[0];
                if (o.HasValue)
                    for (int k = 0; k < 64; ++k)
                        if ((keymaskDelta & 1UL << k) != 0)
                        {
                            LogService.Instance.Log($"Found key {Registry.GetKeyName(k)} in {o.Value.ToChessString()}");
                            DungeonStore.Map[o.Value.Row, o.Value.Col].Key = k;
                        }
            }
            if (changed)
            {
                DungeonStore.KeyMask |= newKeymask;
                DungeonStore.UpdateAnnotatedMapImage();
                OnMapChanged?.Invoke();
            }
            DungeonStore.UpdateMapImage(mapKeybagImage);
        }

        private static void ClearLiveCaptureStatus()
        {
            DungeonStore.IsMapFound = false;
            DungeonStore.IsKeybagFound = false;
            DungeonStore.CurrentKeybag = null;
#if DEBUG
            ClearKeyDistances();
#endif
        }

#if DEBUG
        private static string FormatKeyDistances(List<string> matches) =>
            matches.Count == 0 ? "No matches" : string.Join(Environment.NewLine, matches);

        private static void ClearKeyDistances()
        {
            DungeonStore.MapKeyDistances = "No map capture";
            DungeonStore.KeybagKeyDistances = "No keybag capture";
        }
#endif

        private bool TryProcessWinterface(out bool winterfaceFound)
        {
            winterfaceFound = false;

            using var winterfaceFrame = GameCapture.CaptureWinterface();
            if (winterfaceFrame.Width == 0 || winterfaceFrame.Height == 0)
                return false;

            WinterfaceReader winterfaceReader = new(RawImageView.FromFrame(winterfaceFrame));
            if (!winterfaceReader.HasWinterface())
                return false;

            winterfaceFound = true;
            if (DungeonStore.LastActiveTime == _lastProcessedFloorTime)
                return false;

            if (DungeonStore.IsActive)
            {
                // Just ended floor
                DungeonStore.KeyMask = 0;
                DungeonStore.IsActive = false;
                int floorEndTicks = (int)(DungeonStore.RoomStopwatch.Elapsed.TotalMilliseconds / 600);
                DungeonStore.AddRoomTick(new(-1, -1, floorEndTicks));
            }

            if (string.IsNullOrEmpty(winterfaceReader.ReadField(Field.FinalXP)))
                return false;

            _lastProcessedFloorTime = DungeonStore.LastActiveTime;
            ProcessFinishedFloor(winterfaceReader);
            return true;
        }

        private void NewFloor()
        {
            _keybagCaptureCyclesToSkip = 2;
            DungeonStore.IsActive = true;
            DungeonStore.IsPartial = false;
            DungeonStore.KeyMask = 0;
            DungeonStore.RoomCount = 0;
            DungeonStore.FloorStartTime = DateTimeOffset.Now - TimeSpan.FromMilliseconds(1150); // Empirical
            DungeonStore.Map = new Map(8, 8);
            DungeonStore.RoomTicks.Clear();
            DungeonStore.RoomStopwatch.Restart();
            OnNewFloor?.Invoke();
            LogService.Instance.Log($"Start of floor {++DungeonStore.FloorCounter}");
        }

        private void ProcessFinishedFloor(WinterfaceReader reader)
        {
            var (skillCount, skillTicks) = DungeonStore.Map.SkillDoorStats();
            StringBuilder notesSB = new();
            for (int i = 0; i < DungeonStore.RoomTicks.Count; ++i)
            {
                var (_, _, ticks) = DungeonStore.RoomTicks[i];
                if (ticks >= 20)
                {
                    if (notesSB.Length > 0)
                        _ = notesSB.Append(", ");
                    _ = notesSB.Append($"r{i + 1}: {ticks}t");
                }
            }

            var floorData = reader.Read();
            floorData.Id = DungeonStore.FloorCounter;
            floorData.Timestamp = DungeonStore.LastActiveTime;
            floorData.RoomCount = DungeonStore.RoomCount;
            floorData.DeadEnds = DungeonStore.Map.DeadEndCount();
            floorData.SkillDoors = skillCount;
            floorData.SkillDoorTicks = skillTicks;
            floorData.PossiblePuzzleRooms = DungeonStore.Map.PossiblePuzzleCount();
            floorData.KeyCount = DungeonStore.Map.KeyCount();
            floorData.Notes = notesSB.ToString();
            floorData.Map = DungeonStore.Map.Clone();
            floorData.MapImage = DungeonStore.MapImage.Clone();
            floorData.MapImage.Freeze();
            floorData.RoomTicks = [.. DungeonStore.RoomTicks];
            if (floorData.PartySize == 0)
                floorData.PartySize = DungeonStore.Map.PlayerCount;
            floorData.IsPartial = DungeonStore.IsPartial;

            LogService.Instance.Log($"Floor {DungeonStore.FloorCounter} time={floorData.Time}");

            // Each destination is independent: one failed save must not prevent
            // the remaining saves or adding the completed floor to the UI.
            FileSafety.Try("Saving floor text log", () => File.AppendAllText("floors.txt", floorData.ToTabSeparatedString()));
            FileSafety.Try("Saving floor JSON log", () => FloorHistoryLoader.Append("floors.jsonl", floorData));
            FileSafety.Try("Saving map image", () => ImageWriter.SaveToPng(DungeonStore.MapImage,
                Path.Combine(Settings.Instance.MapSaveLocation, $"{floorData.Timestamp:yyyy-MM-dd HH-mm-ss}.png")));
            RawImage raw = reader.Image.ToRawImage();
            FileSafety.Try("Saving winterface image", () => ImageWriter.SaveCroppedToPng(raw,
                Path.Combine(Settings.Instance.WinterfaceSaveLocation, $"{floorData.Timestamp:yyyy-MM-dd HH-mm-ss}.png"),
                0, 0, WinterfaceReader.WinterfaceWidth, WinterfaceReader.WinterfaceHeight));
            OnFloorCompleted?.Invoke(floorData);
        }
    }
}
