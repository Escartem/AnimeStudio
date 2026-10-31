using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace AnimeStudio.GUI.Core.Tasks
{
    public enum TaskState
    {
        Queued,
        Running,
        Completed,
        Failed,
        Cancelled,
    }

    public sealed class StudioTask : IProgress<int>, IProgress<(int Current, int Total)>
    {
        private static readonly AsyncLocal<StudioTask> current = new();
        private static int lastId;

        private readonly CancellationTokenSource cancellation = new();
        private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Stopwatch clock = new();
        private string status = string.Empty;
        private int progress = -1;
        private long overall;
        private int state;
        private int version;

        internal StudioTask(TaskKind kind, string title, Func<StudioTask, Task> work)
        {
            Id = Interlocked.Increment(ref lastId);
            Kind = kind;
            Title = title;
            Work = work;
        }

        public static StudioTask Current
        {
            get => current.Value;
            internal set => current.Value = value;
        }

        public int Id { get; }
        public TaskKind Kind { get; }
        public string Title { get; }
        internal Func<StudioTask, Task> Work { get; }

        public TaskState State => (TaskState)Volatile.Read(ref state);
        public bool IsActive => State is TaskState.Queued or TaskState.Running;
        public string Status => Volatile.Read(ref status);
        public int Progress => Volatile.Read(ref progress);
        public (int Current, int Total) Overall
        {
            get
            {
                var value = Interlocked.Read(ref overall);
                return ((int)(value >> 32), (int)value);
            }
        }
        public TimeSpan Elapsed => clock.Elapsed;
        public string WaitingFor { get; internal set; }
        public string Result { get; private set; }
        public DateTime FinishedAt { get; private set; }
        public int Version => Volatile.Read(ref version);

        public CancellationToken Token => cancellation.Token;
        public bool IsCancellationRequested => cancellation.IsCancellationRequested;
        public Task Completion => completion.Task;

        public void Cancel()
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            Touch();
        }

        public void SetStatus(string text)
        {
            Volatile.Write(ref status, text ?? string.Empty);
            Touch();
        }

        public void Report(int value)
        {
            Volatile.Write(ref progress, Math.Clamp(value, 0, 100));
            Touch();
        }

        public void Report((int Current, int Total) value)
        {
            Interlocked.Exchange(ref overall, ((long)value.Current << 32) | (uint)value.Total);
            Touch();
        }

        // Back to "can't be measured", for a step whose length isn't known.
        public void ResetProgress()
        {
            Volatile.Write(ref progress, -1);
            Touch();
        }

        internal void Start()
        {
            clock.Start();
            Volatile.Write(ref state, (int)TaskState.Running);
            Touch();
        }

        internal void Finish(TaskState final, string result = null)
        {
            clock.Stop();
            Result = result;
            FinishedAt = DateTime.Now;
            Volatile.Write(ref state, (int)final);
            Touch();
            completion.TrySetResult();
        }

        internal void Touch() => Interlocked.Increment(ref version);

        public override string ToString() => Title;
    }
}
