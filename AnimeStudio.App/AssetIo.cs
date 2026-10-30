using System;
using System.Threading;
using System.Threading.Tasks;

namespace AnimeStudio.App
{
    // models, MonoBehaviours (shared assembly loader) and shaders (shared decompiler) can't be read on several threads
    public static class AssetIo
    {
        private static readonly ReaderWriterLockSlim gate = new(LockRecursionPolicy.SupportsRecursion);
        private const int WaitSlice = 100;

        public static T Run<T>(Func<T> read, CancellationToken token = default)
        {
            Enter(exclusive: true, token);
            try { return read(); }
            finally { gate.ExitWriteLock(); }
        }

        public static void Run(Action read, CancellationToken token = default) => Run(() => { read(); return 0; }, token);

        public static T Shared<T>(Func<T> read, CancellationToken token = default)
        {
            Enter(exclusive: false, token);
            try { return read(); }
            finally { gate.ExitReadLock(); }
        }

        public static void Shared(Action read, CancellationToken token = default) => Shared(() => { read(); return 0; }, token);

        public static T For<T>(ClassIDType type, Func<T> read, CancellationToken token = default)
            => IsShareable(type) ? Shared(read, token) : Run(read, token);

        public static Task<T> RunAsync<T>(Func<T> read, CancellationToken token = default)
            => Task.Run(() => Run(read, token), token);

        public static Task<T> ForAsync<T>(ClassIDType type, Func<T> read, CancellationToken token = default)
            => Task.Run(() => For(type, read, token), token);

        public static bool IsShareable(ClassIDType type) => type switch
        {
            ClassIDType.GameObject or ClassIDType.Animator or ClassIDType.AnimationClip or ClassIDType.Avatar
                or ClassIDType.MonoBehaviour or ClassIDType.MonoScript or ClassIDType.Shader => false,
            _ => true,
        };

        private static void Enter(bool exclusive, CancellationToken token)
        {
            while (!(exclusive ? gate.TryEnterWriteLock(WaitSlice) : gate.TryEnterReadLock(WaitSlice)))
                token.ThrowIfCancellationRequested();
        }
    }
}
