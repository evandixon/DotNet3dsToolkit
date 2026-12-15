using SkyEditor.CtrToolkit;
using SkyEditor.Utilities.AsyncFor;
using System;
using System.IO;
using System.Threading.Tasks;

namespace CtrToolkitConsole
{
    class Program
    {
        private static void PrintUsage()
        {
            Console.WriteLine("Usage: CtrToolkitConsole <Input> <Output> [--format <ncsd|cia>]");
            Console.WriteLine("Input can be a file or a directory, as long as the output is the other");
        }

        private static CtrRomFormat InferFormatFromExtension(string path)
        {
            var extension = Path.GetExtension(path)?.ToLowerInvariant();
            return extension switch
            {
                ".cia" => CtrRomFormat.Cia,
                _ => CtrRomFormat.Ncsd
            };
        }

        static async Task Main(string[] args)
        {
            if (args.Length < 2)
            {
                PrintUsage();
                return;
            }

            var input = args[0];
            var output = args[1];
            CtrRomFormat? formatOverride = null;

            if (!Path.IsPathRooted(input))
            {
                input = Path.Combine(Directory.GetCurrentDirectory(), input);
            }

            if (!Path.IsPathRooted(output))
            {
                output = Path.Combine(Directory.GetCurrentDirectory(), output);
            }

            for (int i = 2; i < args.Length; i += 1)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "--format":
                    case "-f":
                        if (i < args.Length - 1)
                        {
                            if (Enum.TryParse<CtrRomFormat>(args[i + 1], true, out var parsedFormat))
                            {
                                formatOverride = parsedFormat;
                            }
                            else
                            {
                                Console.WriteLine($"Unknown format '{args[i + 1]}'. Supported formats: ncsd, cia.");
                                PrintUsage();
                                return;
                            }
                            i += 1;
                        }
                        else
                        {
                            PrintUsage();
                            return;
                        }
                        break;
                }
            }

            if (File.Exists(input))
            {
                using var file = await ThreeDsRom.LoadFromFile(input);
                await RunWithProgress("Extracting", token => file.Unpack(output, token));
            }
            else if (Directory.Exists(input))
            {
                using var file = ThreeDsRom.LoadFromDirectory(input);
                var format = formatOverride ?? InferFormatFromExtension(output);
                await RunWithProgress("Building", token => file.Save(output, format, token));
            }
            else
            {
                Console.WriteLine($"Input path not found: {input}");
                PrintUsage();
            }
        }

        private static async Task RunWithProgress(string operationLabel, Func<ProgressReportToken, Task> action)
        {
            var token = new ProgressReportToken();
            var consoleLock = new object();
            string? lastLine = null;
            int lastLength = 0;
            bool hasWrittenOutput = false;
            bool hasWrittenNewLine = false;

            void RenderProgress(bool forceNewLine = false)
            {
                lock (consoleLock)
                {
                    var progress = Math.Clamp(token.Progress, 0f, 1f);
                    var percent = (int)Math.Round(progress * 100);
                    var message = string.IsNullOrWhiteSpace(token.Message) ? operationLabel : token.Message;

                    string line;
                    if (token.IsIndeterminate && !token.IsCompleted)
                    {
                        line = $"{message}...";
                    }
                    else
                    {
                        const int barWidth = 20;
                        var filled = (int)Math.Round(progress * barWidth);
                        var bar = new string('#', filled) + new string('-', barWidth - filled);
                        line = $"[{bar}] {percent,3}% {message}";
                    }

                    if (line != lastLine)
                    {
                        lastLine = line;
                        hasWrittenOutput = true;
                        if (Console.IsOutputRedirected)
                        {
                            Console.WriteLine(line);
                        }
                        else
                        {
                            var padded = line.Length < lastLength ? line.PadRight(lastLength) : line;
                            lastLength = Math.Max(lastLength, line.Length);
                            Console.Write($"\r{padded}");
                        }
                    }

                    if (forceNewLine && hasWrittenOutput && !hasWrittenNewLine && !Console.IsOutputRedirected)
                    {
                        Console.WriteLine();
                        hasWrittenNewLine = true;
                    }
                }
            }

            token.ProgressChanged += (_, _) => RenderProgress();
            token.Completed += (_, _) => RenderProgress(forceNewLine: true);

            try
            {
                await action(token);
            }
            finally
            {
                lock (consoleLock)
                {
                    if (hasWrittenOutput && !hasWrittenNewLine && !Console.IsOutputRedirected)
                    {
                        Console.WriteLine();
                        hasWrittenNewLine = true;
                    }
                }
            }
        }
    }
}
