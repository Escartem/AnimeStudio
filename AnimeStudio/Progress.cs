using System;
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

        public static void Reset()
        {
            if (!Silent && !Muted)
            {
                preValue = 0;
                Default.Report(0);
            }
        }

        public static void Report(int current, int total)
        {
            if (!Silent && !Muted)
            {
                var value = (int)(current * 100f / total);
                Report(value);
            }
        }

        public static void ReportOverall(int current, int total)
        {
            if (!Silent)
            {
                Overall.Report((current, total));
            }
        }

        public static void ClearOverall() => ReportOverall(0, 0);

        private static void Report(int value)
        {
            if (value > preValue)
            {
                preValue = value;
                Default.Report(value);
            }
        }
    }
}
