using System;
using AnimeStudio.GUI.Core;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public sealed partial class ResourceUsageViewModel : ObservableObject, IDisposable
    {
        private readonly ResourceMonitor monitor = new();

        [ObservableProperty] private string cpuText = "CPU";
        [ObservableProperty] private string ramText = "RAM";
        [ObservableProperty] private string ioText = "I/O";
        [ObservableProperty] private string details;

        public ResourceUsageViewModel()
        {
            monitor.Sampled += sample =>
            {
                var cpu = $"CPU {Percent(sample.CpuTotal)} (app {sample.CpuProcess:0}%)";
                var ram = sample.RamUsed is { } used && sample.RamTotal is { } total
                    ? $"RAM {Size(used)} / {Size(total)} (app {Size(sample.RamProcess)})"
                    : $"RAM app {Size(sample.RamProcess)}";
                var io = $"I/O {Rate(sample.IoTotal)} (app {Rate(sample.IoProcess)})";
                var details = string.Join(Environment.NewLine,
                    $"CPU: {Percent(sample.CpuTotal)} for the whole machine, {sample.CpuProcess:0.0}% used by AnimeStudio",
                    $"RAM: {(sample.RamUsed is { } u ? Size(u) : "?")} of {(sample.RamTotal is { } t ? Size(t) : "?")} in use, {Size(sample.RamProcess)} by AnimeStudio (working set)",
                    $"Disk: {Rate(sample.IoTotal)} read and written by every disk",
                    $"I/O by AnimeStudio: {Rate(sample.IoProcess)}, every read and write it makes, cached ones included");
                Dispatcher.UIThread.Post(() =>
                {
                    CpuText = cpu;
                    RamText = ram;
                    IoText = io;
                    Details = details;
                });
            };
            monitor.Start();
        }

        public void Dispose() => monitor.Dispose();

        private static string Percent(double? value) => value is { } v ? $"{v:0}%" : "?";

        private static string Size(double bytes) => StudioSession.FormatBytes(bytes);

        private static string Rate(double? bytes) => bytes is { } b ? $"{StudioSession.FormatBytes(b)}/s" : "?";
    }
}
