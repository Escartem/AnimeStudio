using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AnimeStudio.GUI.Core.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public sealed partial class TaskItemViewModel : ObservableObject
    {
        private readonly TaskQueue queue;
        private int version = -1;

        public TaskItemViewModel(TaskQueue queue, StudioTask task)
        {
            this.queue = queue;
            Task = task;
        }

        public StudioTask Task { get; }
        public string Title => Task.Title;

        [ObservableProperty] private string detail;
        [ObservableProperty] private string stateText;
        [ObservableProperty] private string elapsedText;
        [ObservableProperty] private string overallText;
        [ObservableProperty] private int overallValue;
        [ObservableProperty] private int overallTotal;
        [ObservableProperty] private int progress;
        [ObservableProperty] private bool isIndeterminate;
        [ObservableProperty] private bool isActive;
        [ObservableProperty] private bool isRunning;
        [ObservableProperty] private bool isQueued;
        [ObservableProperty] private bool isFailed;
        [ObservableProperty] private bool isCancelled;
        [ObservableProperty] private bool isStopping;

        public bool HasOverall => OverallText != null;

        partial void OnOverallTextChanged(string value) => OnPropertyChanged(nameof(HasOverall));

        [RelayCommand]
        private void Cancel() => queue.Cancel(Task);

        public void Refresh()
        {
            var task = Task;
            var state = task.State;
            if (state == TaskState.Running)
                ElapsedText = Format(task.Elapsed);
            if (task.Version == version)
                return;
            version = task.Version;

            IsActive = task.IsActive;
            IsRunning = state == TaskState.Running;
            IsQueued = state == TaskState.Queued;
            IsFailed = state == TaskState.Failed;
            IsCancelled = state == TaskState.Cancelled;
            IsStopping = task.IsActive && task.IsCancellationRequested;
            var value = task.Progress;
            Progress = Math.Max(value, 0);
            IsIndeterminate = IsQueued || IsStopping || (IsRunning && value < 0);
            var (current, total) = task.Overall;
            OverallText = IsRunning && total > 1 ? $"File {Math.Min(current + 1, total)} of {total}" : null;
            OverallValue = current;
            OverallTotal = Math.Max(total, 1);
            StateText = state switch
            {
                TaskState.Queued => "Queued",
                TaskState.Running when IsStopping => "Stopping",
                TaskState.Running => value >= 0 ? $"{value}%" : string.Empty,
                TaskState.Completed => "Done",
                TaskState.Failed => "Failed",
                _ => "Cancelled",
            };
            Detail = state switch
            {
                TaskState.Queued => task.WaitingFor ?? "Starting...",
                TaskState.Running => string.IsNullOrEmpty(task.Status) ? "Working..." : task.Status,
                _ => task.Result ?? (string.IsNullOrEmpty(task.Status) ? null : task.Status),
            };
            if (!task.IsActive)
                ElapsedText = $"{task.FinishedAt:HH:mm:ss}, took {Format(task.Elapsed)}";
        }

        internal static string Format(TimeSpan elapsed) => elapsed.ToString(elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
    }

    public sealed partial class TasksViewModel : ObservableObject
    {
        private readonly Dictionary<int, TaskItemViewModel> items = new();
        private int queueVersion = -1;

        public TasksViewModel(TaskQueue queue) => Queue = queue;

        public TaskQueue Queue { get; }
        public ObservableCollection<TaskItemViewModel> Active { get; } = new();
        public ObservableCollection<TaskItemViewModel> Finished { get; } = new();

        [ObservableProperty] private TaskItemViewModel primary;
        [ObservableProperty] private string moreText;
        [ObservableProperty] private TaskItemViewModel modal;
        [ObservableProperty] private bool hasActive;
        [ObservableProperty] private bool hasFinished;
        [ObservableProperty] private bool isOpen;
        public int OverallProgress { get; private set; } = -1;

        public bool HasModal => Modal != null;

        partial void OnModalChanged(TaskItemViewModel value) => OnPropertyChanged(nameof(HasModal));

        [RelayCommand]
        private void Toggle() => IsOpen = !IsOpen;

        [RelayCommand]
        private void CancelAll() => Queue.CancelAll();

        [RelayCommand]
        private void ClearFinished() => Queue.ClearFinished();

        public void Refresh()
        {
            if (Queue.Version != queueVersion)
            {
                queueVersion = Queue.Version;
                Sync(Active, Queue.Active);
                Sync(Finished, Queue.Finished);
                var known = Active.Concat(Finished).Select(x => x.Task.Id).ToHashSet();
                foreach (var id in items.Keys.Where(x => !known.Contains(x)).ToList())
                    items.Remove(id);
                HasActive = Active.Count > 0;
                HasFinished = Finished.Count > 0;
            }
            foreach (var item in Active)
                item.Refresh();

            Primary = Active.FirstOrDefault(x => x.IsRunning) ?? Active.FirstOrDefault();
            MoreText = Active.Count > 1 ? $"+{Active.Count - 1}" : null;
            Modal = Active.FirstOrDefault(x => x.IsRunning && x.Task.Kind.Modal);

            var running = Active.Where(x => x.IsRunning).ToList();
            var measured = running.Where(x => !x.IsIndeterminate).ToList();
            OverallProgress = measured.Count > 0 ? (int)measured.Average(x => x.Progress) : -1;
        }

        private void Sync(ObservableCollection<TaskItemViewModel> target, IReadOnlyList<StudioTask> tasks)
        {
            var wanted = tasks.Select(task =>
            {
                if (!items.TryGetValue(task.Id, out var item))
                    items[task.Id] = item = new TaskItemViewModel(Queue, task);
                item.Refresh();
                return item;
            }).ToList();
            if (target.SequenceEqual(wanted))
                return;
            target.Clear();
            foreach (var item in wanted)
                target.Add(item);
        }
    }
}
