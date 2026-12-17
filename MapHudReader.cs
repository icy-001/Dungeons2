using System.Drawing;

namespace Dungeons2
{
    /// <summary>
    /// A struct that reads map and HUD from a <href>RawImageView</href>.
    /// </summary>
    /// <param name="img">
    /// Consists of 2 parts.
    /// - Map is 280 x 280 starting at (0, 0). 
    /// - HUD is is 117 x 154 starting at (0, 280). The keybag portion of the HUD starts at (5, 332).
    /// </param>
    public ref struct MapHudReader(RawImageView img)
    {
        public const int MapWidth = 280, MapHeight = 280;
        public const int KeybagOffsetX = 5, KeybagOffsetY = 52;
        public const int MapKeyOffsetX = 3, MapKeyOffsetY = 6;
        public const int HighlightedMapKeyOffsetX = 1, HighlightedMapKeyOffsetY = 2;
        public const int SkillOffsetX = 1, SkillOffsetY = 2;
        public const int HudStartY = MapHeight;
        internal const int HudMarkerChannelTolerance = 1;
        private const double KeyMatchThreshold = 500;
        private const double KeyMatchMargin = 40;
        private const double SkillMatchThreshold = 500;
        public static readonly Color MapCornerColorMin = Color.FromArgb(100, 87, 65);
        public static readonly Color MapCornerColorMax = Color.FromArgb(117, 104, 83);
        public static readonly uint BaseColor = (uint)Color.FromArgb(150, 145, 105).ToArgb();
        public static readonly uint BossColor = (uint)Color.FromArgb(132, 57, 46).ToArgb();

        public readonly RawImageView Image = img;
        static Registry Registry => Registry.Instance;

#if DEBUG
        internal List<string>? MapKeyMatches { get; init; }
        internal List<string>? KeybagKeyMatches { get; init; }
#endif

        // Color utils
        public static bool ColorBetween(Color color, Color min, Color max)
        {
            return color.R >= min.R && color.R <= max.R &&
                color.G >= min.G && color.G <= max.G &&
                color.B >= min.B && color.B <= max.B;
        }

        public readonly bool HasMap() =>
            // Check for X. On Large, this is (265, 0). On medium and small, this is (137, 0).
            ColorBetween(Color.FromArgb((int)Image[0, 0]), MapCornerColorMin, MapCornerColorMax) &&
            (Image.IsExactMatch(Registry.MapMarker, 265, 0) || Image.IsExactMatch(Registry.MapMarker, 137, 0));

        public readonly bool HasHud() => Image.MatchesTemplate(Registry.HudMarker, 0, HudStartY, HudMarkerChannelTolerance);

        public readonly ulong ReadKeybag()
        {
            ulong mask = 0;
            for (int i = 0; i < 4; ++i)
                for (int j = 0; j < 5; ++j)
                {
                    int x = KeybagOffsetX + 2 + 22 * j, y = HudStartY + KeybagOffsetY + 3 + 20 * i;
                    KeyMatch match = new();
                    for (int k = 0; k < 64; ++k)
                        match.Consider(k, Image.MatchDistance(Registry.GetKeybagKey(k), x, y, match.SearchLimit));
                    // A slot can contain a key without a captured template. Keep checking later slots.
                    if (match.IsConfident)
                    {
                        mask |= 1UL << match.Key;
#if DEBUG
                        KeybagKeyMatches?.Add($"Slot {i * 5 + j + 1}   {Registry.GetKeyName(match.Key)}   {match.Distance:F2}");
#endif
                    }
                }
            return mask;
        }

        public readonly (Map, int) ReadMap()
        {
            Map res = new(8, 8);
            int roomcount = 0;
            for (int x = 0; x < res.Rows; x++)
                for (int y = 0; y < res.Cols; y++)
                    res[x, y] = new();
            for (int i = 0; i < 8; ++i)
                for (int j = 0; j < 8; ++j)
                {
                    ref var room = ref res[i, j];

                    int x = 12 + 32 * j, y = 12 + 32 * i;
                    uint[] sig = Registry.ComputeSignature(Image, x, y);

                    for (int k = 0; k < Registry.RoomSignatures.Length; ++k)
                    {
                        if (Enumerable.SequenceEqual(sig, Registry.RoomSignatures[k]))
                        {
                            room.Doors = (Directions)k;
                            room.Opened = true;
                            ++roomcount;

                            if (Image[x + 23, y + 13] == BaseColor)
                            {
                                room.IsBase = true;
                                res.Base = new(i, j);
                            }
                            else if (Image[x + 21, y + 11] == BossColor)
                            {
                                room.IsBoss = true;
                                res.Boss = new(i, j);
                            }
                            break;
                        }
                    }

                    if (!room.Opened)
                    {
#if DEBUG
                        double distance = ReadDoorIcon(ref room, x, y);
                        if (room.Lock >= 0)
                            MapKeyMatches?.Add($"{new Coord(i, j).ToChessString()}   {Registry.GetKeyName(room.Lock)}   {distance:F2}");
#else
                        ReadDoorIcon(ref room, x, y);
#endif
                    }

                    for (int p = 0; p < 5; ++p)
                        if (Image.IsExactMatch(Registry.GetPlayerDot(p), x + Registry.PlayerDotOffsets[p].X, y + Registry.PlayerDotOffsets[p].Y))
                        {
                            res.PlayerLocations[p] = new(i, j);
                            room.VisitedMask |= (byte)(1 << p);
                        }
                }

            if (!res.HasValidData()) return (new Map(8, 8), 0);
            res.AssignParents();
            return (res, roomcount);
        }

        private readonly double ReadDoorIcon(ref Room room, int x, int y)
        {
            KeyMatch match = new();
            for (int k = 0; k < 64; ++k)
            {
                // Both renderings describe the same key, so they count as one candidate.
                double distance = Math.Min(
                    Image.MatchDistance(Registry.GetMapKeyTemplate(k), x + MapKeyOffsetX, y + MapKeyOffsetY, match.SearchLimit),
                    Image.MatchDistance(Registry.GetHighlightedMapKey(k), x + HighlightedMapKeyOffsetX, y + HighlightedMapKeyOffsetY, match.SearchLimit));
                match.Consider(k, distance);
            }

            if (match.IsConfident)
                room.Lock = match.Key;
            double bestDistance = match.HasCandidate ? match.Distance : SkillMatchThreshold;
            if (bestDistance == 0) return bestDistance;

            for (int k = 0; k < Registry.SkillDoors.Length; ++k)
            {
                double distance = Image.MatchDistance(Registry.GetSkillIcon(k), x + SkillOffsetX, y + SkillOffsetY, bestDistance);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                room.Lock = -1;
                room.SkillDoor = k;
                if (distance == 0) return distance;
            }
            return bestDistance;
        }

        private struct KeyMatch()
        {
            public int Key { get; private set; } = -1;
            public double Distance { get; private set; } = KeyMatchThreshold;
            private double runnerUp = KeyMatchThreshold + KeyMatchMargin;

            public readonly bool HasCandidate => Key >= 0;
            public readonly bool IsConfident => HasCandidate && runnerUp >= Distance + KeyMatchMargin;
            public readonly double SearchLimit => Math.Min(runnerUp, Distance + KeyMatchMargin);

            public void Consider(int key, double distance)
            {
                if (distance < Distance)
                {
                    if (HasCandidate)
                        runnerUp = Distance;
                    Distance = distance;
                    Key = key;
                }
                else if (distance < runnerUp)
                {
                    runnerUp = distance;
                }
            }
        }
    }
}
