using SkyEditor.CtrToolkit;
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
                await file.Unpack(output);
            }
            else if (Directory.Exists(input))
            {
                using var file = ThreeDsRom.LoadFromDirectory(input);
                var format = formatOverride ?? InferFormatFromExtension(output);
                await file.Save(output, format);
            }
            else
            {
                Console.WriteLine($"Input path not found: {input}");
                PrintUsage();
            }
        }
    }
}
