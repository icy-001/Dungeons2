namespace Dungeons2
{
    internal sealed class RoomOpeningOdds
    {
        private const long GameTick = 600 * TimeSpan.TicksPerMillisecond;
        private const int CacheBlockSize = 256;
        // Bound work on the UI thread even if an unusually large target is typed.
        private const int MaxCachedTicks = 6000;

        private readonly (int Ticks, int Count)[] _samples;
        private readonly List<double[]> _cdfs = [];
        private double[] _sum = [];
        private int _capacity = -1;

        public RoomOpeningOdds(IEnumerable<int> ticks)
        {
            _samples = ticks.GroupBy(value => value).Select(group => (group.Key, group.Count()))
                .OrderBy(sample => sample.Key).ToArray();
            SampleCount = _samples.Sum(sample => sample.Count);
        }

        public int SampleCount { get; }

        public double? Estimate(int roomsLeft, TimeSpan timeLeft, TimeSpan currentRoomElapsed)
        {
            if (SampleCount == 0)
                return null;

            int laterRooms = roomsLeft - 1;
            long elapsedTicks = (currentRoomElapsed.Ticks + GameTick - 1) / GameTick;
            long budget = (timeLeft.Ticks + currentRoomElapsed.Ticks) / GameTick;
            long maxLaterTicks = (long)laterRooms * _samples[^1].Ticks;
            int qualifyingSamples = 0;
            double hits = 0;

            // Condition the next room on how long it has already lasted.
            foreach (var sample in _samples)
            {
                if (sample.Ticks < elapsedTicks)
                    continue;
                qualifyingSamples += sample.Count;

                long laterBudget = budget - sample.Ticks;
                if (laterBudget < (long)laterRooms * _samples[0].Ticks)
                    continue;
                if (laterBudget >= maxLaterTicks)
                {
                    hits += sample.Count;
                    continue;
                }
                if (laterBudget > MaxCachedTicks)
                    return null;

                EnsureCdf(laterRooms, (int)laterBudget);
                hits += sample.Count * _cdfs[laterRooms][(int)laterBudget];
            }

            return qualifyingSamples == 0 ? null : Math.Clamp(hits / qualifyingSamples, 0, 1);
        }

        private void EnsureCdf(int rooms, int budget)
        {
            if (budget > _capacity)
            {
                _capacity = Math.Min(MaxCachedTicks, (budget / CacheBlockSize + 1) * CacheBlockSize);
                _sum = new double[_capacity + 1];
                _sum[0] = 1;
                _cdfs.Clear();
                _cdfs.Add(Enumerable.Repeat(1.0, _capacity + 1).ToArray());
            }

            while (_cdfs.Count <= rooms)
            {
                var next = new double[_capacity + 1];
                foreach (var sample in _samples)
                {
                    if (sample.Ticks > _capacity)
                        break;
                    double weight = (double)sample.Count / SampleCount;
                    for (int tick = sample.Ticks; tick <= _capacity; tick++)
                        next[tick] += _sum[tick - sample.Ticks] * weight;
                }

                var cdf = new double[_capacity + 1];
                double total = 0;
                for (int tick = 0; tick <= _capacity; tick++)
                {
                    total += next[tick];
                    cdf[tick] = total;
                }
                _cdfs.Add(cdf);
                _sum = next;
            }
        }
    }
}
