using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace AnimeStudio
{
    // what went wrong while one input file was read, its threads share it
    public sealed class FileReport
    {
        private readonly HashSet<(string, long)> unreadable = new();
        private string error;

        public string Error
        {
            get { lock (unreadable) return error; }
        }

        public int ObjectErrors
        {
            get { lock (unreadable) return unreadable.Count; }
        }

        // a read error the loaders caught and logged
        public void LoadError(string message, Exception e = null)
        {
            lock (unreadable)
                error ??= e == null ? message : $"{message}: {e.GetType().FullName}: {e.Message}";
        }

        // an object counts once, however often it is read
        public void ObjectError(string assetsFile, long pathID)
        {
            lock (unreadable)
                unreadable.Add((assetsFile, pathID));
        }
    }

    // One JSON line per input file a run walked, so a caller can tell "read, nothing there" from "not read":
    // processed, no_assets or failed (a read error, or an exception on that file), with the number of objects that
    // couldn't be parsed. A file the run never reached has no line.
    public sealed class ProcessedList : IDisposable
    {
        private readonly object gate = new();
        private readonly StreamWriter writer;
        private readonly Dictionary<string, FileReport> reports = new();
        private readonly Dictionary<string, bool> waiting = new();
        private readonly HashSet<string> written = new();

        // set while a map build that an export follows walks the files, the export writes their lines
        public bool Deferred { get; set; }

        public ProcessedList(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
        }

        public FileReport ReportFor(string file)
        {
            lock (gate)
            {
                if (!reports.TryGetValue(file, out var report))
                    reports.Add(file, report = new FileReport());
                return report;
            }
        }

        public void Done(string file, bool hasAssets)
        {
            lock (gate)
            {
                if (Deferred)
                {
                    waiting[file] = hasAssets;
                    return;
                }
                var error = ReportFor(file).Error;
                Write(file, error != null ? "failed" : hasAssets ? "processed" : "no_assets", error);
            }
        }

        public void Fail(string file, Exception e)
        {
            lock (gate)
                Write(file, "failed", $"{e.GetType().FullName}: {e.Message}");
        }

        // at the end of a run that wasn't stopped, for the files the export didn't load again
        public void Complete()
        {
            lock (gate)
            {
                Deferred = false;
                foreach (var (file, hasAssets) in waiting)
                    Done(file, hasAssets);
            }
        }

        // under gate
        private void Write(string file, string status, string error)
        {
            if (!written.Add(file))
                return;
            var line = new StringWriter();
            using (var json = new JsonTextWriter(line))
            {
                json.WriteStartObject();
                json.WritePropertyName("file");
                json.WriteValue(file);
                json.WritePropertyName("status");
                json.WriteValue(status);
                json.WritePropertyName("object_errors");
                json.WriteValue(ReportFor(file).ObjectErrors);
                if (error != null)
                {
                    json.WritePropertyName("error");
                    json.WriteValue(error);
                }
                json.WriteEndObject();
            }
            writer.WriteLine(line.ToString());
        }

        public void Dispose() => writer.Dispose();
    }
}
