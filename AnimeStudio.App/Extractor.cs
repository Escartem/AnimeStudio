using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace AnimeStudio.App
{
    public sealed class Extractor
    {
        private readonly Game game;
        private readonly Action<string> status;

        public Extractor(Game game, Action<string> status = null)
        {
            this.game = game;
            this.status = status ?? Logger.Info;
        }

        public int ExtractFolder(string path, string savePath, CancellationToken token = default)
        {
            var files = FileSearch.All(path).ToArray();
            var extractedCount = 0;
            Progress.Reset();
            for (int i = 0; i < files.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var fileSavePath = Path.Combine(savePath, Path.GetRelativePath(path, Path.GetDirectoryName(files[i])));
                extractedCount += ExtractFile(files[i], fileSavePath);
                Progress.Report(i + 1, files.Length);
            }
            return extractedCount;
        }

        public int ExtractFiles(string[] fileNames, string savePath, CancellationToken token = default)
        {
            var extractedCount = 0;
            Progress.Reset();
            for (var i = 0; i < fileNames.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                extractedCount += ExtractFile(fileNames[i], savePath);
                Progress.Report(i + 1, fileNames.Length);
            }
            return extractedCount;
        }

        public int ExtractFile(string fileName, string savePath)
        {
            try
            {
                return ExtractFileCore(fileName, savePath);
            }
            catch (Exception e)
            {
                Logger.Error($"Error while extracting {fileName}", e);
                return 0;
            }
        }

        private int ExtractFileCore(string fileName, string savePath)
        {
            if (game?.Hooks.ExtractFile(fileName, savePath) is { } extracted)
            {
                return extracted;
            }

            return ExtractReader(new FileReader(fileName).PreProcessing(game), savePath);
        }

        private int ExtractReader(FileReader file, string savePath)
        {
            using var reader = file;
            switch (reader.FileType)
            {
                case FileType.GZipFile:
                    return ExtractReader(CompressedFile.OpenGZip(reader), savePath);
                case FileType.BrotliFile:
                    return ExtractReader(CompressedFile.OpenBrotli(reader), savePath);
                case FileType.WebFile:
                    return ExtractWebDataFile(reader, savePath);
                case FileType.BlkFile:
                    return ExtractBlkFile(reader, savePath);
                case FileType.BlockFile:
                    return ExtractBlockFile(reader, savePath);
                case FileType.BundleFile:
                case var type when GameManager.GetFormat(type) != null:
                    return ExtractArchive(reader, savePath);
                default:
                    return 0;
            }
        }

        private int ExtractArchive(FileReader reader, string savePath)
        {
            status($"Decompressing {reader.FileName} ...");
            try
            {
                using var file = ArchiveFile.Open(reader, game);
                return ExtractStreamFiles(Unpacked(savePath, reader), file.fileList);
            }
            catch (InvalidCastException)
            {
                LogMismatch(ArchiveFile.ExpectedGameClass(reader.FileType));
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading {reader.FullPath}", e);
            }
            finally
            {
                reader.Dispose();
            }
            return 0;
        }

        private int ExtractWebDataFile(FileReader reader, string savePath)
        {
            status($"Decompressing {reader.FileName} ...");
            var file = new WebFile(reader);
            return ExtractStreamFiles(Unpacked(savePath, reader), file.fileList);
        }

        private int ExtractBlkFile(FileReader reader, string savePath)
        {
            status($"Decompressing {reader.FileName} ...");
            try
            {
                using var stream = BlkUtils.Decrypt(reader, (Blk)game);
                return ExtractChained(reader, stream, savePath);
            }
            catch (InvalidCastException)
            {
                LogMismatch(nameof(Blk));
                return 0;
            }
        }

        private int ExtractBlockFile(FileReader reader, string savePath)
        {
            status($"Decompressing {reader.FileName} ...");
            using var stream = new OffsetStream(reader.BaseStream, 0);
            return ExtractChained(reader, stream, savePath);
        }

        // containers stored back to back, each starts where the previous one ended
        private int ExtractChained(FileReader reader, OffsetStream stream, string savePath)
        {
            var total = 0;
            var subSavePath = Unpacked(savePath, reader);
            while (stream.Remaining > 0)
            {
                var start = stream.AbsolutePosition;
                stream.Offset = start;
                var dummyPath = Path.Combine(reader.FullPath, start.ToString("X8"));
                total += ExtractArchive(new FileReader(dummyPath, stream, true), subSavePath);
                // an unknown container doesn't move the stream
                if (stream.AbsolutePosition <= start)
                {
                    Logger.Warning($"Stopped reading {reader.FileName} at 0x{start:X8}, no known container there");
                    break;
                }
            }
            return total;
        }

        private void LogMismatch(string expected)
            => Logger.Error($"Game type mismatch, Expected {expected} but got {game.Name} ({game.GetType().Name}) !!");

        private static string Unpacked(string savePath, FileReader reader) => Path.Combine(savePath, reader.FileName + "_unpacked");

        private static int ExtractStreamFiles(string extractPath, List<StreamFile> fileList)
        {
            if (fileList == null || fileList.Count == 0)
                return 0;

            int extractedCount = 0;
            foreach (var file in fileList)
            {
                if (file.stream == null)
                    continue;
                var filePath = SafePath.Combine(extractPath, file.path);
                Directory.CreateDirectory(Path.GetDirectoryName(filePath));
                if (!File.Exists(filePath))
                {
                    try
                    {
                        using var fileStream = File.Create(filePath);
                        file.stream.CopyTo(fileStream);
                    }
                    catch
                    {
                        // the next run would take it as done
                        File.Delete(filePath);
                        throw;
                    }
                    extractedCount++;
                }
                file.stream.Dispose();
            }
            return extractedCount;
        }
    }
}
