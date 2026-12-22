using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace AnimeStudio
{
    // log.txt.gz, compressed by its own thread, the file is complete after each write
    public sealed class FileLogger : ILogger, IDisposable
    {
        private const int Enough = 1 << 18;
        private const int Full = 1 << 23;
        private const int Delay = 1000;

        private static readonly byte[] header = { 0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 0xFF };

        private readonly object gate = new object();
        private readonly Thread thread;
        private readonly PosixSignalRegistration[] signals;
        private ArrayBufferWriter<byte> waiting = new ArrayBufferWriter<byte>(Enough);
        private ArrayBufferWriter<byte> taken = new ArrayBufferWriter<byte>(Enough);
        private long logged, takenUpTo, written;
        private bool hurry, closed, stopped;
        private LoggerEvent prefixEvent;
        private long prefixSecond;
        private string prefix;

        private readonly FileStream file;
        private readonly MemoryStream packed = new MemoryStream();
        private readonly DeflateStream deflate;
        private byte[] ending = Array.Empty<byte>();
        private long end;
        private uint crc = uint.MaxValue;
        private uint size;

        public FileLogger()
        {
            file = Open();
            packed.Write(header);
            // a third smaller than 1, 6 is slower for 2% less
            deflate = new DeflateStream(packed, new ZLibCompressionOptions { CompressionLevel = 5 });
            AppDomain.CurrentDomain.ProcessExit += OnExit;
            AppDomain.CurrentDomain.UnhandledException += OnExit;
            // Ctrl+C and the like don't raise ProcessExit, they still end the process after this
            signals = new[] { PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGTERM, PosixSignal.SIGHUP }
                .Select(x => PosixSignalRegistration.Create(x, _ => Flush())).ToArray();
            thread = new Thread(Run) { IsBackground = true, Name = "Log file" };
            thread.Start();
        }

        public void Log(LoggerEvent loggerEvent, string message)
        {
            lock (gate)
            {
                while (waiting.WrittenCount >= Full && !closed)
                    Monitor.Wait(gate);
                if (closed)
                    return;

                var now = DateTime.Now;
                if (now.Ticks / TimeSpan.TicksPerSecond != prefixSecond || loggerEvent != prefixEvent)
                {
                    prefixSecond = now.Ticks / TimeSpan.TicksPerSecond;
                    prefixEvent = loggerEvent;
                    prefix = $"[{now}][{loggerEvent}] ";
                }
                var before = waiting.WrittenCount;
                Encoding.UTF8.GetBytes(prefix, waiting);
                Encoding.UTF8.GetBytes(message, waiting);
                Encoding.UTF8.GetBytes(Environment.NewLine, waiting);
                logged++;
                if (before == 0 || before < Enough && waiting.WrittenCount >= Enough)
                    Monitor.PulseAll(gate);
                if (loggerEvent == LoggerEvent.Error)
                    Flush();
            }
        }

        public void Flush()
        {
            lock (gate)
            {
                var last = logged;
                if (written >= last)
                    return;
                hurry = true;
                Monitor.PulseAll(gate);
                while (written < last && !stopped)
                    Monitor.Wait(gate);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                closed = true;
                Monitor.PulseAll(gate);
            }
            thread.Join();
        }

        private void OnExit(object sender, EventArgs e) => Flush();

        private void Run()
        {
            Exception error = null;
            try
            {
                while (Take())
                    Write(taken.WrittenSpan);
            }
            catch (Exception e)
            {
                error = e;
            }
            deflate.Dispose();
            file.Dispose();
            AppDomain.CurrentDomain.ProcessExit -= OnExit;
            AppDomain.CurrentDomain.UnhandledException -= OnExit;
            foreach (var signal in signals)
                signal.Dispose();
            lock (gate)
            {
                closed = stopped = true;
                Monitor.PulseAll(gate);
            }
            if (error != null)
                Logger.OnFileError(this, error);
        }

        private bool Take()
        {
            if (taken.Capacity > Full * 2)
                taken = new ArrayBufferWriter<byte>(Enough);
            taken.ResetWrittenCount();
            lock (gate)
            {
                written = takenUpTo;
                Monitor.PulseAll(gate);
                while (waiting.WrittenCount == 0)
                {
                    if (closed)
                        return false;
                    Monitor.Wait(gate);
                }
                var until = Environment.TickCount64 + Delay;
                while (!closed && !hurry && waiting.WrittenCount < Enough && until - Environment.TickCount64 is > 0 and var left)
                    Monitor.Wait(gate, (int)left);
                hurry = false;
                (waiting, taken) = (taken, waiting);
                takenUpTo = logged;
                Monitor.PulseAll(gate);
                return true;
            }
        }

        private void Write(ReadOnlySpan<byte> text)
        {
            deflate.Write(text);
            deflate.Flush();
            foreach (var value in text)
                crc = SevenZip.CRC.Table[(byte)(crc ^ value)] ^ (crc >> 8);
            size += (uint)text.Length;
            var length = packed.Length;

            // an empty last block, the checksum and the size, the next write replaces them
            var next = new byte[10];
            next[0] = 3;
            BinaryPrimitives.WriteUInt32LittleEndian(next.AsSpan(2), ~crc);
            BinaryPrimitives.WriteUInt32LittleEndian(next.AsSpan(6), size);
            packed.Write(next);
            try
            {
                file.Position = end;
                file.Write(packed.GetBuffer(), 0, (int)packed.Length);
            }
            catch (Exception)
            {
                try
                {
                    file.SetLength(end);
                    file.Position = end;
                    file.Write(ending);
                }
                catch (IOException) { }
                throw;
            }
            ending = next;
            end += length;
            packed.SetLength(0);
        }

        // log.txt.gz, log_2.txt.gz when another instance has that one, each with its previous one
        private static FileStream Open()
        {
            Directory.CreateDirectory(Logger.LogDirectory);
            for (var i = 1; ; i++)
            {
                var name = Path.Combine(Logger.LogDirectory, i == 1 ? "log" : $"log_{i}");
                try
                {
                    return Open(name, i == 1);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 100 && File.Exists(name + ".txt.gz")) { }
            }
        }

        private static FileStream Open(string name, bool first)
        {
            // held as long as the instance lives. Elsewhere only None is a lock, and only for .NET programs
            var share = OperatingSystem.IsWindows() ? FileShare.Read : FileShare.None;
            var path = name + ".txt.gz";
            var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, share, 0);
            try
            {
                if (file.Length > 0)
                {
                    // copied, a moved file could be the one another instance just opened
                    var time = File.GetLastWriteTimeUtc(path);
                    using (var previous = File.Create(name + "_prev.txt.gz"))
                        file.CopyTo(previous);
                    file.SetLength(0);
                    if (first && DeletePlain("log.txt", time))
                        DeletePlain("log_prev.txt", time);
                }
                return file;
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        // from versions that didn't compress, kept when one of them runs or did after us
        private static bool DeletePlain(string name, DateTime time)
        {
            var path = Path.Combine(Logger.LogDirectory, name);
            try
            {
                if (!File.Exists(path))
                    return true;
                if (File.GetLastWriteTimeUtc(path) > time)
                    return false;
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 0, FileOptions.DeleteOnClose).Dispose();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
