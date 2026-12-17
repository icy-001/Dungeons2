namespace Dungeons2
{
    internal static class FloorThemes
    {
        public static IReadOnlyList<string> Names { get; } =
            Array.AsReadOnly(new[] { "Frozen", "Abandoned 1", "Furnished", "Abandoned 2", "Occult", "Warped" });

        public static int GetEligibleThemeIndex(FloorData floor)
        {
            if (floor.IsPartial || floor.PartySize != 1 || floor.Bonus != 1 || floor.Size != "Large")
                return -1;

            return floor.FloorNumber switch
            {
                <= 11 => 0,
                <= 17 => 1,
                <= 29 => 2,
                <= 35 => 3,
                <= 47 => 4,
                <= 60 => 5,
                _ => -1
            };
        }
    }
}
