using System;
using System.Threading;

namespace AnimeStudio
{
    public static class Progress
    {
        public static bool Silent = false;
        [ThreadStatic]
        public static bool Muted;
        public static IProgress<int> Default = new Progress<int>();
        public static IProgress<(int Current, int Total)> Overall = new Progress<(int, int)>();
        private static int preValue;

        // each GUI task has its own progress
        private sealed class Route
        {
            public IProgress<int> Step;
            public IProgress<(int, int)> Overall;
            public int PreValue;
        }

        private static readonly AsyncLocal<Route> route = new();

        public static void RouteTo(IProgress<int> step, IProgress<(int Current, int Total)> overall)
            => route.Value = new Route { Step = step, Overall = overall };

        public static void Reset()
        {
            if (Silent || Muted)
                return;
            if (route.Value is { } current)
            {
                current.PreValue = 0;
                current.Step.Report(0);
                return;
            }
            preValue = 0;
            Default.Report(0);
        }

        public static void Report(int current, int total)
        {
            if (!Silent && !Muted && total > 0)
                Report((int)(current * 100f / total));
        }

        public static void ReportOverall(int current, int total)
        {
            if (Silent)
                return;
            if (route.Value is { } scoped)
                scoped.Overall.Report((current, total));
            else
                Overall.Report((current, total));
        }

        public static void ClearOverall() => ReportOverall(0, 0);

        private static void Report(int value)
        {
            if (route.Value is { } current)
            {
                if (value > current.PreValue)
                {
                    current.PreValue = value;
                    current.Step.Report(value);
                }
                return;
            }
            if (value > preValue)
            {
                preValue = value;
                Default.Report(value);
            }
        }
    }
}
