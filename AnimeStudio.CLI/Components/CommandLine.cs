using System;
using System.IO;
using System.Linq;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace AnimeStudio.CLI
{
    public static class CommandLine
    {
        public static void Init(string[] args)
        {
            var rootCommand = RegisterOptions();
            var parseResult = CommandLineParser.Parse(rootCommand, args, new ParserConfiguration());
            var exitCode = parseResult.Invoke(new InvocationConfiguration());
            if (exitCode != 0)
                Environment.ExitCode = exitCode;
        }
        public static RootCommand RegisterOptions()
        {
            var optionsBinder = new OptionsBinder();
            var rootCommand = new RootCommand();

            rootCommand.Options.Add(optionsBinder.Silent);
            rootCommand.Options.Add(optionsBinder.LoggerFlags);
            rootCommand.Options.Add(optionsBinder.TypeFilter);
            rootCommand.Options.Add(optionsBinder.NameFilter);
            rootCommand.Options.Add(optionsBinder.TypeNameFilter);
            rootCommand.Options.Add(optionsBinder.ContainerFilter);
            rootCommand.Options.Add(optionsBinder.GameName);
            rootCommand.Options.Add(optionsBinder.MapOp);
            rootCommand.Options.Add(optionsBinder.MapType);
            rootCommand.Options.Add(optionsBinder.MapName);
            rootCommand.Options.Add(optionsBinder.UnityVersion);
            rootCommand.Options.Add(optionsBinder.GroupAssetsType);
            rootCommand.Options.Add(optionsBinder.AssetExportType);
            rootCommand.Options.Add(optionsBinder.Key);
            rootCommand.Options.Add(optionsBinder.AIFile);
            rootCommand.Options.Add(optionsBinder.DummyDllFolder);
            rootCommand.Arguments.Add(optionsBinder.Input);
            rootCommand.Arguments.Add(optionsBinder.Output);

            rootCommand.SetAction(parseResult => Program.Run(optionsBinder.GetOptions(parseResult)));
            rootCommand.Subcommands.Add(BenchCommand());
            rootCommand.Subcommands.Add(BenchDiffCommand());

            return rootCommand;
        }

        private static Command BenchCommand()
        {
            var game = new Option<string>("--game") { Description = "Specify Game.", Required = true };
            var unityVersion = new Option<string>("--unity_version") { Description = "Specify Unity version." };
            var dump = new Option<FileInfo>("--dump") { Description = "Write every loaded object to this file, for bench-diff." };
            var hash = new Option<bool>("--hash") { Description = "Add the hash of each object's bytes to the dump." };
            var deep = new Option<bool>("--deep") { Description = "Also hash streamed texture / audio data and decoded mesh buffers (implies --hash)." };
            var report = new Option<FileInfo>("--report") { Description = "Write the measurements as JSON." };
            var deps = new Option<bool>("--resolve_deps") { Description = "Resolve external dependencies like the GUI option." };
            var noScene = new Option<bool>("--no_scene") { Description = "Skip building the scene tree and class structures." };
            var eager = new Option<bool>("--eager") { Description = "Decompress every block when a bundle is opened (the pre-lazy behaviour)." };
            var spill = new Option<int?>("--spill_above") { Description = "Decode blocks larger than this many bytes to a temp file (default 64 MB)." };
            var threads = new Option<int?>("--threads") { Description = "Files read at the same time (1 reads them one by one)." };
            var memory = new Option<string>("--memory") { Description = "Memory strategy: ram, balanced (default) or disk." };
            var sceneDump = new Option<FileInfo>("--scene_dump") { Description = "Write the scene tree to this file, to compare two builds." };
            var input = new Argument<string>("input_path") { Description = "Input file, folder, or .txt list of files." };

            var command = new Command("bench", "Load files like the GUI and report time, memory and GC per phase.");
            command.Options.Add(game);
            command.Options.Add(unityVersion);
            command.Options.Add(dump);
            command.Options.Add(hash);
            command.Options.Add(deep);
            command.Options.Add(report);
            command.Options.Add(deps);
            command.Options.Add(noScene);
            command.Options.Add(eager);
            command.Options.Add(spill);
            command.Options.Add(threads);
            command.Options.Add(memory);
            command.Options.Add(sceneDump);
            command.Arguments.Add(input);
            command.SetAction(result => Bench.Run(new BenchOptions
            {
                GameName = result.GetRequiredValue(game),
                UnityVersion = result.GetValue(unityVersion),
                Dump = result.GetValue(dump),
                Hash = result.GetValue(hash),
                Deep = result.GetValue(deep),
                Report = result.GetValue(report),
                ResolveDependencies = result.GetValue(deps),
                NoScene = result.GetValue(noScene),
                Eager = result.GetValue(eager),
                SpillAbove = result.GetValue(spill),
                Threads = result.GetValue(threads),
                Memory = result.GetValue(memory),
                SceneDump = result.GetValue(sceneDump),
                Input = result.GetRequiredValue(input),
            }));
            return command;
        }

        private static Command BenchDiffCommand()
        {
            var left = new Argument<FileInfo>("before") { Description = "Dump from the reference build." };
            var right = new Argument<FileInfo>("after") { Description = "Dump from the build to check." };
            var max = new Option<int>("--max") { Description = "Examples shown per difference kind.", DefaultValueFactory = _ => 20 };

            var command = new Command("bench-diff", "Compare two bench dumps.");
            command.Arguments.Add(left);
            command.Arguments.Add(right);
            command.Options.Add(max);
            command.SetAction(result => Bench.Diff(result.GetRequiredValue(left), result.GetRequiredValue(right), result.GetValue(max)) == 0 ? 0 : 1);
            return command;
        }
    }
    public class Options
    {
        public bool Silent { get; set; }
        public LoggerEvent[] LoggerFlags { get; set; }
        public string[] TypeFilter { get; set; }
        public Regex[] NameFilter { get; set; }
        public Dictionary<ClassIDType, Regex[]> TypeNameFilter { get; set; }
        public Regex[] ContainerFilter { get; set; }
        public string GameName { get; set; }
        public MapOpType MapOp { get; set; }
        public ExportListType MapType { get; set; }
        public string MapName { get; set; }
        public string UnityVersion { get; set; }
        public AssetGroupOption GroupAssetsType { get; set; }
        public ExportType AssetExportType { get; set; }
        public byte Key { get; set; }
        public FileInfo AIFile { get; set; }
        public DirectoryInfo DummyDllFolder { get; set; }
        public FileInfo Input { get; set; }
        public DirectoryInfo Output { get; set; }
    }

    public class OptionsBinder
    {
        public readonly Option<bool> Silent;
        public readonly Option<LoggerEvent[]> LoggerFlags;
        public readonly Option<string[]> TypeFilter;
        public readonly Option<Regex[]> NameFilter;
        public readonly Option<Dictionary<ClassIDType, Regex[]>> TypeNameFilter;
        public readonly Option<Regex[]> ContainerFilter;
        public readonly Option<string> GameName;
        public readonly Option<MapOpType> MapOp;
        public readonly Option<ExportListType> MapType;
        public readonly Option<string> MapName;
        public readonly Option<string> UnityVersion;
        public readonly Option<AssetGroupOption> GroupAssetsType;
        public readonly Option<ExportType> AssetExportType;
        public readonly Option<byte> Key;
        public readonly Option<FileInfo> AIFile;
        public readonly Option<DirectoryInfo> DummyDllFolder;
        public readonly Argument<FileInfo> Input;
        public readonly Argument<DirectoryInfo> Output;

        public OptionsBinder()
        {
            Silent = new Option<bool>("--silent")
            {
                Description = "Hide log messages."
            };
            LoggerFlags = new Option<LoggerEvent[]>("--logger_flags")
            {
                Description = "Flags to control toggle log events.",
                AllowMultipleArgumentsPerToken = true,
                HelpName = "Verbose|Debug|Info|etc.."
            };
            TypeFilter = new Option<string[]>("--types")
            {
                Description = "Specify unity class type(s)",
                AllowMultipleArgumentsPerToken = true,
                HelpName = "Texture2D|Shader:Parse|Sprite:Both|etc.."
            };
            NameFilter = new Option<Regex[]>("--names")
            {
                Description = "Specify name regex filter(s).",
                AllowMultipleArgumentsPerToken = true,
                CustomParser = ParseRegexFilter
            };
            TypeNameFilter = new Option<Dictionary<ClassIDType, Regex[]>>("--type_names")
            {
                Description = "Name regex filter(s) of one type, Type=regex (repeatable). For that type they replace --names.",
                AllowMultipleArgumentsPerToken = true,
                HelpName = "Type=regex",
                CustomParser = ParseTypeNameFilter
            };
            ContainerFilter = new Option<Regex[]>("--containers")
            {
                Description = "Specify container regex filter(s).",
                AllowMultipleArgumentsPerToken = true,
                CustomParser = ParseRegexFilter
            };
            GameName = new Option<string>("--game")
            {
                Description = "Specify Game.",
                Required = true
            };
            MapOp = new Option<MapOpType>("--map_op")
            {
                Description = "Specify which map to build. CABMap alone uses the one of --map_name to load the files the input depends on."
            };
            MapType = new Option<ExportListType>("--map_type")
            {
                Description = "AssetMap output type."
            };
            MapName = new Option<string>("--map_name")
            {
                Description = "Specify AssetMap file name.",
                DefaultValueFactory = _ => "assets_map"
            };
            UnityVersion = new Option<string>("--unity_version")
            {
                Description = "Specify Unity version."
            };
            GroupAssetsType = new Option<AssetGroupOption>("--group_assets")
            {
                Description = "Specify how exported assets should be grouped."
            };
            AssetExportType = new Option<ExportType>("--export_type")
            {
                Description = "Specify how assets should be exported."
            };
            AIFile = new Option<FileInfo>("--ai_file")
            {
                Description = "Asset index with the original paths of the containers, for GI and ZZZ. For ZZZ the one picked in the GUI is used without it."
            };
            DummyDllFolder = new Option<DirectoryInfo>("--dummy_dlls")
            {
                Description = "Folder with the DLLs of the game, to read the fields of its scripts. Its Managed folder is used when there is one."
            };
            Input = new Argument<FileInfo>("input_path")
            {
                Description = "Input file/folder."
            }.AcceptLegalFilePathsOnly();
            Output = new Argument<DirectoryInfo>("output_path")
            {
                Description = "Output folder."
            }.AcceptLegalFilePathsOnly();

            Key = new Option<byte>("--key")
            {
                Description = "XOR key to decrypt MiHoYoBinData.",
                CustomParser = result => ParseKey(result.Tokens.Single().Value)
            };

            LoggerFlags.Validators.Add(FilterValidator);
            TypeFilter.Validators.Add(FilterValidator);
            NameFilter.Validators.Add(FilterValidator);
            ContainerFilter.Validators.Add(FilterValidator);
            AIFile.Validators.Add(LegalPathValidator);
            DummyDllFolder.Validators.Add(LegalPathValidator);
            Key.Validators.Add(result =>
            {
                if (result.Tokens.Count == 0)
                {
                    return;
                }

                var value = result.Tokens.Single().Value;
                try
                {
                    ParseKey(value);
                }
                catch (Exception e)
                {
                    result.AddError("Invalid byte value.\n" + e.Message);
                }
            });
            GameName.Validators.Add(result =>
            {
                var value = result.GetValueOrDefault<string>();
                if (GameManager.GetGame(value) == null)
                {
                    result.AddError($"Invalid game. {GameManager.SupportedGames()}");
                }
            });

            GameName.CompletionSources.Add(GameManager.Games.Select(x => x.Name).ToArray());

            LoggerFlags.DefaultValueFactory = _ => new LoggerEvent[] { LoggerEvent.Debug, LoggerEvent.Info, LoggerEvent.Warning, LoggerEvent.Error };
            GroupAssetsType.DefaultValueFactory = _ => AssetGroupOption.ByType;
            AssetExportType.DefaultValueFactory = _ => ExportType.Convert;
            MapOp.DefaultValueFactory = _ => MapOpType.None;
            MapType.DefaultValueFactory = _ => ExportListType.XML;
        }
        
        public byte ParseKey(string value)
        {
            if (value.StartsWith("0x"))
            {
                value = value[2..];
                return Convert.ToByte(value, 0x10);
            }
            else
            {
                return byte.Parse(value);
            }
        }

        public void FilterValidator(OptionResult result)
        {
            var values = result.Tokens.Select(x => x.Value).ToArray();
            if (values.Length == 1 && File.Exists(values[0]))
            {
                return;
            }

            foreach (var val in values)
            {
                if (string.IsNullOrWhiteSpace(val))
                {
                    result.AddError("Empty string.");
                    return;
                }

                try
                {
                    Regex.Match("", val, RegexOptions.IgnoreCase);
                }
                catch (ArgumentException e)
                {
                    result.AddError("Invalid Regex.\n" + e.Message);
                    return;
                }
            }
        }

        public void LegalPathValidator(OptionResult result)
        {
            foreach (var value in result.Tokens.Select(x => x.Value))
            {
                try
                {
                    Path.GetFullPath(value);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
                {
                    result.AddError("Invalid path.\n" + e.Message);
                    return;
                }
            }
        }

        private Dictionary<ClassIDType, Regex[]> ParseTypeNameFilter(ArgumentResult result)
        {
            var items = new List<(ClassIDType Type, Regex Regex)>();
            foreach (var value in result.Tokens.Select(x => x.Value))
            {
                var at = value.IndexOf('=');
                if (at < 0 || string.IsNullOrWhiteSpace(value[(at + 1)..]))
                {
                    result.AddError($"Invalid --type_names value \"{value}\", expected Type=regex.");
                    continue;
                }
                // by name only, Enum.TryParse also takes numbers and lists
                var typeName = Enum.GetNames<ClassIDType>().FirstOrDefault(x => x.Equals(value[..at], StringComparison.OrdinalIgnoreCase));
                if (typeName == null)
                {
                    result.AddError($"Invalid --type_names value \"{value}\", \"{value[..at]}\" is not a Unity class type.");
                    continue;
                }
                try
                {
                    items.Add((Enum.Parse<ClassIDType>(typeName), new Regex(value[(at + 1)..], RegexOptions.IgnoreCase)));
                }
                catch (ArgumentException e)
                {
                    result.AddError($"Invalid --type_names value \"{value}\", invalid regex.\n{e.Message}");
                }
            }
            return items.GroupBy(x => x.Type).ToDictionary(x => x.Key, x => x.Select(y => y.Regex).ToArray());
        }

        private Regex[] ParseRegexFilter(ArgumentResult result)
        {
            var items = new List<Regex>();
            var values = result.Tokens.Select(x => x.Value).ToArray();
            if (values.Length == 1 && File.Exists(values[0]))
            {
                var number = 0;
                foreach (var line in File.ReadLines(values[0]))
                {
                    number++;
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    try
                    {
                        items.Add(new Regex(line, RegexOptions.IgnoreCase));
                    }
                    catch (ArgumentException e)
                    {
                        Console.Error.WriteLine($"Line {number} of {values[0]} is skipped: {e.Message}");
                    }
                }
            }
            else
            {
                foreach (var value in values)
                {
                    try
                    {
                        items.Add(new Regex(value, RegexOptions.IgnoreCase));
                    }
                    catch (ArgumentException e)
                    {
                        result.AddError("Invalid Regex.\n" + e.Message);
                    }
                }
            }

            return items.ToArray();
        }

        public Options GetOptions(ParseResult parseResult) =>
        new()
        {
            Silent = parseResult.GetValue(Silent),
            LoggerFlags = parseResult.GetValue(LoggerFlags),
            TypeFilter = parseResult.GetValue(TypeFilter),
            NameFilter = parseResult.GetValue(NameFilter),
            TypeNameFilter = parseResult.GetValue(TypeNameFilter),
            ContainerFilter = parseResult.GetValue(ContainerFilter),
            GameName = parseResult.GetRequiredValue(GameName),
            MapOp = parseResult.GetValue(MapOp),
            MapType = parseResult.GetValue(MapType),
            MapName = parseResult.GetValue(MapName),
            UnityVersion = parseResult.GetValue(UnityVersion),
            GroupAssetsType = parseResult.GetValue(GroupAssetsType),
            AssetExportType = parseResult.GetValue(AssetExportType),
            Key = parseResult.GetValue(Key),
            AIFile = parseResult.GetValue(AIFile),
            DummyDllFolder = parseResult.GetValue(DummyDllFolder),
            Input = parseResult.GetRequiredValue(Input),
            Output = parseResult.GetRequiredValue(Output)
        };
    }
}
