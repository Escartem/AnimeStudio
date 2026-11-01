using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Avalonia.Controls;

namespace AnimeStudio.GUI.Avalonia.Services
{
    internal sealed partial class TaskbarProgress
    {
        internal enum State
        {
            None = 0,
            Indeterminate = 1,
            Normal = 2,
            Error = 4,
        }

        [GeneratedComInterface]
        [Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
        internal partial interface ITaskbarList3
        {
            // ITaskbarList
            void HrInit();
            void AddTab(nint hwnd);
            void DeleteTab(nint hwnd);
            void ActivateTab(nint hwnd);
            void SetActiveAlt(nint hwnd);
            // ITaskbarList2
            void MarkFullscreenWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
            // ITaskbarList3
            void SetProgressValue(nint hwnd, ulong completed, ulong total);
            void SetProgressState(nint hwnd, State state);
        }

        private static readonly Guid TaskbarListClass = new("56FDF344-FD6D-11d0-958A-006097C9A090");
        private const uint InprocServer = 1;

        [LibraryImport("ole32.dll")]
        private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

        private readonly ITaskbarList3 taskbar;
        private readonly nint window;
        private State lastState = State.None;
        private int lastValue = -1;

        private TaskbarProgress(ITaskbarList3 taskbar, nint window)
        {
            this.taskbar = taskbar;
            this.window = window;
        }

        public static TaskbarProgress Create(Window window)
        {
            if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle()?.Handle is not { } handle || handle == 0)
                return null;
            try
            {
                var iid = typeof(ITaskbarList3).GUID;
                if (CoCreateInstance(TaskbarListClass, 0, InprocServer, iid, out var instance) != 0)
                    return null;
                var wrappers = new StrategyBasedComWrappers();
                var taskbar = (ITaskbarList3)wrappers.GetOrCreateObjectForComInstance(instance, CreateObjectFlags.None);
                Marshal.Release(instance);
                taskbar.HrInit();
                return new TaskbarProgress(taskbar, handle);
            }
            catch (Exception e)
            {
                Logger.Verbose($"Taskbar progress unavailable: {e.Message}");
                return null;
            }
        }

        // -1 is indeterminate
        public void Update(bool busy, int progress, bool failed = false)
        {
            var state = !busy ? (failed ? State.Error : State.None) : progress < 0 ? State.Indeterminate : State.Normal;
            var value = state == State.Normal ? progress : state == State.Error ? 100 : -1;
            if (state == lastState && value == lastValue)
                return;
            try
            {
                if (state != lastState)
                    taskbar.SetProgressState(window, state);
                if (value >= 0)
                    taskbar.SetProgressValue(window, (ulong)value, 100);
            }
            catch (Exception e)
            {
                Logger.Verbose($"Taskbar progress failed: {e.Message}");
            }
            lastState = state;
            lastValue = value;
        }
    }
}
