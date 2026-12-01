using System;
using System.Threading.Tasks;

namespace AnimeStudio.GUI.Core
{
    internal static class TaskExtensions
    {
        // errors get to the crash handler right away
        public static async void Forget(this Task task)
        {
            try
            {
                await task;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
}
