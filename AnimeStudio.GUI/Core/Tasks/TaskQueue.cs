using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AnimeStudio.GUI.Core.Tasks
{
    // a task starts when nothing running or queued before it conflicts with it, work starts on the UI thread
    public sealed class TaskQueue
    {
        private const int KeepFinished = 10;

        private readonly object gate = new();
        private readonly List<StudioTask> active = new();
        private readonly List<StudioTask> finished = new();
        private readonly SynchronizationContext context;
        private int version;

        public TaskQueue(SynchronizationContext context = null) => this.context = context ?? SynchronizationContext.Current;

        public int Version => Volatile.Read(ref version);

        public IReadOnlyList<StudioTask> Active
        {
            get
            {
                lock (gate)
                    return active.ToList();
            }
        }

        public IReadOnlyList<StudioTask> Finished
        {
            get
            {
                lock (gate)
                    return finished.ToList();
            }
        }

        public IReadOnlyList<StudioTask> WouldCancel(TaskKind kind)
        {
            if (kind.Supersedes == TaskResource.None)
                return Array.Empty<StudioTask>();
            lock (gate)
                return active.Where(x => (x.Kind.Uses & kind.Supersedes) != 0 && !x.IsCancellationRequested).ToList();
        }

        public StudioTask Enqueue(TaskKind kind, string title, Func<StudioTask, Task> work)
        {
            var task = new StudioTask(kind, title, work);
            lock (gate)
            {
                foreach (var other in active.Where(x => (x.Kind.Uses & kind.Supersedes) != 0).ToList())
                {
                    if (other.State == TaskState.Queued)
                        Retire(other, TaskState.Cancelled, $"Replaced by {title}");
                    else
                        other.Cancel();
                }
                active.Add(task);
                Changed();
            }
            Pump();
            return task;
        }

        public void Cancel(StudioTask task)
        {
            lock (gate)
            {
                if (task.State == TaskState.Queued && active.Contains(task))
                    Retire(task, TaskState.Cancelled, "Cancelled before it started");
                else
                    task.Cancel();
                Changed();
            }
            Pump();
        }

        public void CancelAll()
        {
            lock (gate)
            {
                foreach (var task in active.ToList())
                {
                    if (task.State == TaskState.Queued)
                        Retire(task, TaskState.Cancelled, "Cancelled before it started");
                    else
                        task.Cancel();
                }
                Changed();
            }
        }

        public void ClearFinished()
        {
            lock (gate)
            {
                finished.Clear();
                Changed();
            }
        }

        private void Pump()
        {
            var starting = new List<StudioTask>();
            lock (gate)
            {
                for (var i = 0; i < active.Count; i++)
                {
                    var task = active[i];
                    if (task.State != TaskState.Queued)
                        continue;
                    var blocker = active.Where((other, j) => other != task && (other.State == TaskState.Running || j < i) && other.Kind.ConflictsWith(task.Kind)).FirstOrDefault();
                    if (blocker != null)
                    {
                        var waiting = blocker.IsCancellationRequested ? $"Waiting for {blocker.Title} to stop" : $"Waiting for {blocker.Title}";
                        if (task.WaitingFor != waiting)
                        {
                            task.WaitingFor = waiting;
                            task.Touch();
                        }
                        continue;
                    }
                    task.WaitingFor = null;
                    task.Start();
                    starting.Add(task);
                }
                if (starting.Count > 0)
                    Changed();
            }
            foreach (var task in starting)
            {
                if (context != null)
                    context.Post(_ => Run(task), null);
                else
                    Task.Run(() => Run(task));
            }
        }

        private async void Run(StudioTask task)
        {
            try
            {
                await Execute(task);
                Complete(task, task.IsCancellationRequested ? TaskState.Cancelled : TaskState.Completed);
            }
            catch (OperationCanceledException)
            {
                Complete(task, TaskState.Cancelled);
            }
            catch (Exception e)
            {
                Logger.Error($"{task.Title} failed", e);
                Complete(task, TaskState.Failed, e.Message);
            }
        }

        // its own async flow, so the status it sets stays in the task
        private static async Task Execute(StudioTask task)
        {
            StudioTask.Current = task;
            Progress.RouteTo(task, task);
            await task.Work(task);
        }

        private void Complete(StudioTask task, TaskState state, string result = null)
        {
            lock (gate)
            {
                Retire(task, state, result);
                Changed();
            }
            Pump();
        }

        // under gate
        private void Retire(StudioTask task, TaskState state, string result)
        {
            active.Remove(task);
            task.Finish(state, result);
            if (task.Kind.Brief && state == TaskState.Completed)
                return;
            finished.Insert(0, task);
            if (finished.Count > KeepFinished)
                finished.RemoveRange(KeepFinished, finished.Count - KeepFinished);
        }

        private void Changed() => Interlocked.Increment(ref version);
    }
}
