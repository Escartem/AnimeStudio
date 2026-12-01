using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace AnimeStudio.GUI.Services
{
    internal static class ClipboardService
    {
        public static async Task CopyAsync(this Visual control, Func<IClipboard, Task> copy)
        {
            if (TopLevel.GetTopLevel(control)?.Clipboard is not { } clipboard)
                return;
            try
            {
                await copy(clipboard);
            }
            catch (Exception e)
            {
                Logger.Warning($"Unable to copy: {e.Message}");
            }
        }
    }
}
