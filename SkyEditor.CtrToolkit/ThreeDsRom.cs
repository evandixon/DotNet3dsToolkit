using SkyEditor.CtrToolkit.Ctr;
using SkyEditor.IO;
using SkyEditor.IO.Binary;
using SkyEditor.IO.FileSystem;
using SkyEditor.Utilities.AsyncFor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SkyEditor.CtrToolkit
{
    public enum CtrRomFormat
    {
        Ncsd,
        Cia
    }

    public class ThreeDsRom : IDisposable
    {
        public static async Task<ThreeDsRom> Load(string filename)
        {
            var rom = new ThreeDsRom();
            await rom.OpenFile(filename).ConfigureAwait(false);
            return rom;
        }

        public static async Task<ThreeDsRom> Load(string filename, IFileSystem fileSystem)
        {
            var rom = new ThreeDsRom(fileSystem);
            await rom.OpenFile(filename).ConfigureAwait(false);
            return rom;
        }

        public static async Task<ThreeDsRom> Load(BinaryFile file)
        {
            var rom = new ThreeDsRom(file);
            await rom.OpenFile(file).ConfigureAwait(false);
            return rom;
        }

        public static Task<ThreeDsRom> LoadFromFile(string filename)
        {
            return Load(filename);
        }

        public static Task<ThreeDsRom> LoadFromFile(string filename, IFileSystem fileSystem)
        {
            return Load(filename, fileSystem);
        }

        public static async Task<ThreeDsRom> LoadFromFile(IReadOnlyBinaryDataAccessor data, bool disposeData = false)
        {
            var virtualFileSystem = PhysicalFileSystem.Instance;
            var virtualPath = Path.Combine(Path.GetTempPath(), "SkyEditor.IO.CTR", Guid.NewGuid().ToString());
            var rom = new ThreeDsRom(data, disposeData, virtualPath, virtualFileSystem, true);
            await rom.OpenFile(data).ConfigureAwait(false);
            return rom;
        }

        public static ThreeDsRom LoadFromDirectory(string directory, IFileSystem fileSystem)
        {
            return new ThreeDsRom(null, false, directory, fileSystem, false);
        }

        public static ThreeDsRom LoadFromDirectory(string directory)
        {
            return LoadFromDirectory(directory, PhysicalFileSystem.Instance);
        }

        public static async Task<bool> IsThreeDsRom(BinaryFile file)
        {
            return await NcsdFile.IsNcsd(file).ConfigureAwait(false)
                || await CiaFile.IsCia(file).ConfigureAwait(false)
                || await NcchPartition.IsNcch(file).ConfigureAwait(false)
                || await RomFs.IsRomFs(file).ConfigureAwait(false)
                || await ExeFs.IsExeFs(file).ConfigureAwait(false);
        }

        public ThreeDsRom()
            : this(null, false, CreateTempVirtualPath(), PhysicalFileSystem.Instance, true)
        {
        }

        public ThreeDsRom(IFileSystem fileSystem)
            : this(null, false, CreateTempVirtualPath(), fileSystem, true)
        {
            CurrentFileSystem = fileSystem;
        }

        public ThreeDsRom(BinaryFile file)
            : this(file, false, CreateTempVirtualPath(), PhysicalFileSystem.Instance, true)
        {
        }

        public ThreeDsRom(RomFs romFs, int partitionIndex = 0)
            : this()
        {
            Container = new SingleNcchPartitionContainer(new NcchPartition(romFs), partitionIndex);
        }

        public ThreeDsRom(ExeFs exefs, int partitionIndex = 0)
            : this()
        {
            Container = new SingleNcchPartitionContainer(new NcchPartition(exefs: exefs), partitionIndex);
        }

        public ThreeDsRom(NcchPartition ncch, int partitionIndex = 0)
            : this()
        {
            Container = new SingleNcchPartitionContainer(ncch, partitionIndex);
        }

        protected ThreeDsRom(IReadOnlyBinaryDataAccessor? data, bool disposeData, string virtualPath, IFileSystem virtualFileSystem, bool disposeVirtualPath)
        {
            RawData = data;
            this.disposeData = disposeData;
            CurrentFileSystem = virtualFileSystem;
            FileSystem = new CtrFileSystem(this, virtualPath, virtualFileSystem, disposeVirtualPath);
        }

        private static string CreateTempVirtualPath()
        {
            return Path.Combine(Path.GetTempPath(), "SkyEditor.IO.CTR", Guid.NewGuid().ToString());
        }

        private readonly bool disposeData;

        internal INcchPartitionContainer? Container { get; set; }
        public NcchPartition[] Partitions => Container?.Partitions ?? throw new InvalidOperationException("ROM has not yet been initialized");
        private IReadOnlyBinaryDataAccessor? RawData { get; set; }
        private IFileSystem? CurrentFileSystem { get; set; }

        /// <summary>
        /// A developer-friendly way of interacting with the ROM file system.
        /// Changes made here will be reflected when the ROM is saved with <see cref="Save(string, CtrRomFormat, ProgressReportToken?)"/>.
        /// </summary>
        public CtrFileSystem FileSystem { get; protected set; }

        public async Task OpenFile(string filename, IFileSystem fileSystem)
        {
            CurrentFileSystem = fileSystem;

            if (fileSystem.FileExists(filename))
            {
                var binaryFile = new BinaryFile(filename, CurrentFileSystem);
                RawData = binaryFile;

                await OpenFile(binaryFile).ConfigureAwait(false);
            }
            else if (fileSystem.DirectoryExists(filename))
            {
                FileSystem.Dispose();
                FileSystem = new CtrFileSystem(this, filename, fileSystem, false);
            }
            else
            {
                throw new FileNotFoundException("Could not find file or directory at the given path", filename);
            }
        }

        public async Task OpenFile(IReadOnlyBinaryDataAccessor file)
        {
            var virtualFileSystem = CurrentFileSystem ?? PhysicalFileSystem.Instance;
            FileSystem.Dispose();
            FileSystem = new CtrFileSystem(this, CreateTempVirtualPath(), virtualFileSystem, true);

            if (await NcsdFile.IsNcsd(file).ConfigureAwait(false))
            {
                Container = await NcsdFile.Load(file).ConfigureAwait(false);
            }
            else if (file is BinaryFile binaryFile && await CiaFile.IsCia(binaryFile).ConfigureAwait(false))
            {
                Container = await CiaFile.Load(file).ConfigureAwait(false);
            }
            else if (await NcchPartition.IsNcch(file).ConfigureAwait(false))
            {
                Container = new SingleNcchPartitionContainer(await NcchPartition.Load(file).ConfigureAwait(false));
            }
            else if (await RomFs.IsRomFs(file).ConfigureAwait(false))
            {
                Container = new SingleNcchPartitionContainer(new NcchPartition(romfs: await RomFs.Load(file).ConfigureAwait(false)));
            }
            else if (await ExeFs.IsExeFs(file).ConfigureAwait(false))
            {
                Container = new SingleNcchPartitionContainer(new NcchPartition(exefs: await ExeFs.Load(file).ConfigureAwait(false)));
            }
            else
            {
                throw new BadImageFormatException(Properties.Resources.ThreeDsRom_UnsupportedFileFormat);
            }
        }

        public async Task OpenFile(string filename)
        {
            await OpenFile(filename, CurrentFileSystem ?? PhysicalFileSystem.Instance).ConfigureAwait(false);
        }

        public NcchPartition? GetPartitionOrDefault(int partitionIndex)
        {
            if (Container != null && Partitions.Length > partitionIndex)
            {
                return Partitions[partitionIndex];
            }
            else
            {
                return null;
            }
        }

        public async Task ExtractFiles(string directoryName, IFileSystem fileSystem, ProgressReportToken? progressReportToken = null)
        {
            List<ProcessingProgressedToken>? extractionProgressedTokens = null;
            if (progressReportToken != null)
            {
                extractionProgressedTokens = new List<ProcessingProgressedToken>();
                progressReportToken.IsIndeterminate = false;
            }

            void onExtractionTokenProgressed(object? sender, EventArgs e)
            {
                if (progressReportToken != null && extractionProgressedTokens != null)
                {
                    var total = extractionProgressedTokens.Select(t => t.TotalFileCount).Sum();
                    if (total > 0)
                    {
                        progressReportToken.Progress = (float)extractionProgressedTokens.Select(t => t.ProcessedFileCount).Sum() / total;
                    }
                }
            }

            if (!fileSystem.DirectoryExists(directoryName))
            {
                fileSystem.CreateDirectory(directoryName);
            }

            var tasks = new List<Task>();
            for (int i = 0; i < Partitions.Length; i++)
            {
                var partitionIndex = i; // Prevents race conditions with i changing inside Task.Run's
                var partition = GetPartitionOrDefault(i);

                if (partition == null)
                {
                    continue;
                }

                if (partition.ExeFs != null)
                {
                    ProcessingProgressedToken? exefsExtractionProgressedToken = null;
                    if (extractionProgressedTokens != null)
                    {
                        exefsExtractionProgressedToken = new ProcessingProgressedToken();
                        exefsExtractionProgressedToken.FileCountChanged += onExtractionTokenProgressed;
                        extractionProgressedTokens.Add(exefsExtractionProgressedToken);
                    }
                    tasks.Add(partition.ExeFs.ExtractFiles(Path.Combine(directoryName, GetExeFsDirectoryName(partitionIndex)), fileSystem, exefsExtractionProgressedToken));
                }

                if (partition.Header != null)
                {
                    ProcessingProgressedToken? headerExtractionProgressedToken = null;
                    if (extractionProgressedTokens != null)
                    {
                        headerExtractionProgressedToken = new ProcessingProgressedToken
                        {
                            TotalFileCount = 1
                        };
                        headerExtractionProgressedToken.FileCountChanged += onExtractionTokenProgressed;
                        extractionProgressedTokens.Add(headerExtractionProgressedToken);
                    }
                    tasks.Add(Task.Run(() =>
                    {
                        fileSystem.WriteAllBytes(Path.Combine(directoryName, GetHeaderFileName(partitionIndex)), partition.Header.ToBinary().ReadArray());
                        headerExtractionProgressedToken?.IncrementProcessedFileCount();
                    }));
                }

                if (partition.ExHeader != null)
                {
                    ProcessingProgressedToken? exHeaderExtractionProgressedToken = null;
                    if (extractionProgressedTokens != null)
                    {
                        exHeaderExtractionProgressedToken = new ProcessingProgressedToken
                        {
                            TotalFileCount = 1
                        };
                        exHeaderExtractionProgressedToken.FileCountChanged += onExtractionTokenProgressed;
                        extractionProgressedTokens.Add(exHeaderExtractionProgressedToken);
                    }
                    tasks.Add(Task.Run(() =>
                    {
                        fileSystem.WriteAllBytes(Path.Combine(directoryName, GetExHeaderFileName(partitionIndex)), partition.ExHeader.ToByteArray());
                        exHeaderExtractionProgressedToken?.IncrementProcessedFileCount();
                    }));
                }

                if (partition.RomFs != null)
                {
                    ProcessingProgressedToken? romfsExtractionProgressedToken = null;
                    if (extractionProgressedTokens != null)
                    {
                        romfsExtractionProgressedToken = new ProcessingProgressedToken();
                        romfsExtractionProgressedToken.FileCountChanged += onExtractionTokenProgressed;
                        extractionProgressedTokens.Add(romfsExtractionProgressedToken);
                    }

                    tasks.Add(Task.Run(() => partition.RomFs.ExtractFiles(Path.Combine(directoryName, GetRomFsDirectoryName(partitionIndex)), fileSystem, romfsExtractionProgressedToken)));
                }
            }

            if (Container is NcsdFile ncsd)
            {
                tasks.Add(Task.Run(() =>
                {
                    fileSystem.WriteAllBytes(Path.Combine(directoryName, "NcsdHeader.bin"), ncsd.Header.ToByteArray());
                }));
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);

            if (progressReportToken != null)
            {
                progressReportToken.Progress = 1;
                progressReportToken.IsCompleted = true;
            }
        }

        public async Task ExtractFiles(string directoryName, ProgressReportToken? progressReportToken = null)
        {
            await ExtractFiles(directoryName, CurrentFileSystem ?? PhysicalFileSystem.Instance, progressReportToken).ConfigureAwait(false);
        }

        public Task Unpack(string targetDir, IFileSystem provider, ProgressReportToken? progressReportToken = null)
        {
            return ExtractFiles(targetDir, provider, progressReportToken);
        }

        public Task Unpack(string targetDir, ProgressReportToken? progressReportToken = null)
        {
            return ExtractFiles(targetDir, PhysicalFileSystem.Instance, progressReportToken);
        }

        public string GetRomFsDirectoryName(int partitionId)
        {
            if (Container?.IsDlcContainer == true)
            {
                return "RomFS-" + partitionId.ToString();
            }
            else
            {
                return partitionId switch
                {
                    0 => "RomFS",
                    1 => "Manual",
                    2 => "DownloadPlay",
                    6 => "N3DSUpdate",
                    7 => "O3DSUpdate",
                    _ => "RomFS-" + partitionId.ToString(),
                };
            }
        }

        public static string GetExeFsDirectoryName(int partitionId)
        {
            return partitionId switch
            {
                0 => "ExeFS",
                _ => "ExeFS-" + partitionId.ToString(),
            };
        }

        public static string GetHeaderFileName(int partitionId)
        {
            return partitionId switch
            {
                0 => "Header.bin",
                _ => "Header-" + partitionId.ToString() + ".bin",
            };
        }

        public static string GetExHeaderFileName(int partitionId)
        {
            return partitionId switch
            {
                0 => "ExHeader.bin",
                _ => "ExHeader-" + partitionId.ToString() + ".bin",
            };
        }

        public static string GetPlainRegionFileName(int partitionId)
        {
            return partitionId switch
            {
                0 => "PlainRegion.txt",
                _ => "PlainRegion-" + partitionId.ToString() + ".txt",
            };
        }

        public static string GetLogoFileName(int partitionId)
        {
            return partitionId switch
            {
                0 => "Logo.bin",
                _ => "Logo-" + partitionId.ToString() + ".bin",
            };
        }

        /// <summary>
        /// Builds a new ROM based on current ROM data and any changes made with <see cref="FileSystem"/>.
        /// </summary>
        /// <param name="filename">Filename of the new ROM</param>
        /// <param name="format">The output ROM format</param>
        /// <param name="provider">The file system to contain the new ROM. Use <see cref="Save(string, CtrRomFormat, ProgressReportToken?)"/> if you want your OS's file system.</param>
        /// <param name="progressReportToken">Optional token for reporting save progress.</param>
        public async Task Save(string filename, CtrRomFormat format, IFileSystem provider, ProgressReportToken? progressReportToken = null)
        {
            if (format == CtrRomFormat.Cia)
            {
                throw new NotImplementedException("Writing CIA files is not yet implemented.");
            }
            if (format != CtrRomFormat.Ncsd)
            {
                throw new ArgumentOutOfRangeException(nameof(format), $"Unsupported ROM format: {format}");
            }

            float maxReportedProgress = 0f;
            var saveProgressLock = new object();
            void ReportSaveProgress(float progress)
            {
                if (progressReportToken == null)
                {
                    return;
                }

                lock (saveProgressLock)
                {
                    var clamped = Math.Min(1f, Math.Max(0f, progress));
                    if (clamped > maxReportedProgress)
                    {
                        maxReportedProgress = clamped;
                        progressReportToken.Progress = clamped;
                    }
                }
            }

            if (progressReportToken != null)
            {
                progressReportToken.IsIndeterminate = false;
                progressReportToken.IsCompleted = false;
                progressReportToken.Message = "Building partitions...";
                progressReportToken.Progress = 0;
            }

            CartridgeNcsdHeader ncsdHeader;
            if (FileSystem.FileExists("/NcsdHeader.bin"))
            {
                ncsdHeader = new CartridgeNcsdHeader(FileSystem.ReadAllBytes("/NcsdHeader.bin"));
            }
            else
            {
                ncsdHeader = new CartridgeNcsdHeader();
            }

            var partitionIndices = new List<int>();
            for (int i = 0; i < 8; i++)
            {
                if (FileSystem.FileExists("/" + GetHeaderFileName(i)))
                {
                    partitionIndices.Add(i);
                }
            }

            if (partitionIndices.Count == 0)
            {
                throw new InvalidOperationException("No NCCH partitions found to save.");
            }

            var partitionSlots = new NcchPartition?[8];
            var highestPartitionIndex = -1;
            var builtPartitionCount = 0;
            foreach (var i in partitionIndices)
            {
                var headerFilename = "/" + GetHeaderFileName(i);

                var exHeaderFilename = "/" + GetExHeaderFileName(i);
                if (!FileSystem.FileExists(exHeaderFilename))
                {
                    exHeaderFilename = string.Empty;
                }

                var exeFsDirName = "/" + GetExeFsDirectoryName(i);
                if (!FileSystem.DirectoryExists(exeFsDirName))
                {
                    exeFsDirName = null;
                }

                var romFsDirName = "/" + GetRomFsDirectoryName(i);
                if (!FileSystem.DirectoryExists(romFsDirName))
                {
                    var altRomFsDirName = "/RomFS-" + i;
                    romFsDirName = FileSystem.DirectoryExists(altRomFsDirName) ? altRomFsDirName : null;
                }

                var plainRegionFilename = "/" + GetPlainRegionFileName(i);
                if (!FileSystem.FileExists(plainRegionFilename))
                {
                    plainRegionFilename = null;
                }

                var logoFilename = "/" + GetLogoFileName(i);
                if (!FileSystem.FileExists(logoFilename))
                {
                    logoFilename = null;
                }

                ProcessingProgressedToken? partitionBuildToken = null;
                if (progressReportToken != null)
                {
                    var completedCount = builtPartitionCount;
                    partitionBuildToken = new ProcessingProgressedToken();
                    partitionBuildToken.ProgressChanged += (_, _) =>
                    {
                        var partitionProgress = partitionBuildToken.IsIndeterminate
                            ? 0f
                            : Math.Min(1f, Math.Max(0f, partitionBuildToken.Progress));
                        ReportSaveProgress(0.5f * ((completedCount + partitionProgress) / partitionIndices.Count));
                    };
                }

                partitionSlots[i] = await NcchPartition.Build(
                    headerFilename,
                    exHeaderFilename,
                    exeFsDirName,
                    romFsDirName,
                    plainRegionFilename,
                    logoFilename,
                    FileSystem,
                    partitionBuildToken).ConfigureAwait(false);
                builtPartitionCount++;
                highestPartitionIndex = i;
            }

            var partitions = partitionSlots.Take(highestPartitionIndex + 1).ToArray();

            if (progressReportToken != null)
            {
                ReportSaveProgress(0.5f);
                progressReportToken.Message = "Writing ROM file...";
            }

            using var ncsd = new NcsdFile(ncsdHeader, partitions!);

            var outputDir = Path.GetDirectoryName(filename);
            if (!string.IsNullOrEmpty(outputDir) && !provider.DirectoryExists(outputDir))
            {
                provider.CreateDirectory(outputDir);
            }
            if (provider.FileExists(filename))
            {
                provider.DeleteFile(filename);
            }

            using var stream = provider.OpenFile(filename);
            using var outputFile = new BinaryFile(stream);

            long estimatedSize = 0x4000;
            foreach (var partition in partitions)
            {
                if (partition != null)
                {
                    estimatedSize += 0x4000;
                    estimatedSize += partition.ExeFs?.ToByteArray().Length ?? 0;
                    estimatedSize += partition.RomFs?.Data?.Length ?? 0;
                    estimatedSize += partition.Logo?.Length ?? 0;
                    estimatedSize += !string.IsNullOrEmpty(partition.PlainRegion) ? partition.PlainRegion!.Length : 0;
                }
            }
            outputFile.SetLength(estimatedSize);

            ProgressReportToken? writeToken = null;
            if (progressReportToken != null)
            {
                writeToken = new ProgressReportToken();
                writeToken.ProgressChanged += (_, _) =>
                {
                    var writeProgress = writeToken.IsIndeterminate
                        ? 0f
                        : Math.Min(1f, Math.Max(0f, writeToken.Progress));
                    ReportSaveProgress(0.5f + (0.5f * writeProgress));
                };
            }

            await ncsd.WriteBinary(outputFile, writeToken).ConfigureAwait(false);

            var lastPartition = ncsd.Header.Partitions.LastOrDefault(p => p.Length > 0);
            if (lastPartition.Length > 0)
            {
                var actualLength = ((long)lastPartition.Offset + lastPartition.Length) * 0x200;
                outputFile.SetLength(actualLength);
            }

            if (progressReportToken != null)
            {
                progressReportToken.Progress = 1.0f;
                progressReportToken.IsCompleted = true;
            }
        }

        /// <summary>
        /// Builds a new ROM based on current ROM data and any changes made with <see cref="FileSystem"/>.
        /// </summary>
        /// <param name="filename">Filename of the new ROM</param>
        /// <param name="format">The output ROM format</param>
        /// <param name="progressReportToken">Optional token for reporting save progress.</param>
        public async Task Save(string filename, CtrRomFormat format = CtrRomFormat.Ncsd, ProgressReportToken? progressReportToken = null)
        {
            await Save(filename, format, PhysicalFileSystem.Instance, progressReportToken).ConfigureAwait(false);
        }

        #region IDisposable Support
        private bool disposedValue = false; // To detect redundant calls

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    if (disposeData && RawData is IDisposable disposableRawData)
                    {
                        disposableRawData.Dispose();
                    }

                    FileSystem.Dispose();

                    if (Container is IDisposable disposableContainer)
                    {
                        disposableContainer.Dispose();
                    }
                }

                disposedValue = true;
            }
        }

        public void Dispose()
        {
            Dispose(true);
        }

        #endregion
    }
}
