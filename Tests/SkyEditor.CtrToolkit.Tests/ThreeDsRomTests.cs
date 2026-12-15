using AwesomeAssertions;
using SkyEditor.CtrToolkit.Ctr;
using SkyEditor.IO.Binary;
using SkyEditor.Utilities.AsyncFor;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]  // Required to run tests synchronously (can't open multiple memory mapped file instances with the current implementation)

namespace SkyEditor.CtrToolkit.Tests
{
    [Collection("3DS ROM Tests")]
    public class ThreeDsRomTests
    {
        public static IEnumerable<object[]> NcsdTestData()
        {
            // Assume we're in SkyEditor.CtrToolkit/Tests/SkyEditor.CtrToolkit.Tests/bin/Debug/net11
            // We're looking for SkyEditor.CtrToolkit/TestData
            foreach (var filename in Directory.GetFiles("../../../../TestData", "*.3ds"))
            {
                yield return new object[] { filename };
            }
        }

        public static IEnumerable<object[]> CiaTestData()
        {
            // Assume we're in SkyEditor.CtrToolkit/Tests/SkyEditor.CtrToolkit.Tests/bin/Debug/net11
            // We're looking for SkyEditor.CtrToolkit/TestData
            foreach (var filename in Directory.GetFiles("../../../../TestData", "*.cia"))
            {
                yield return new object[] { filename };
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task ReadsNcchPartitions(string filename)
        {
            using var rom = new ThreeDsRom();
            await rom.OpenFile(filename);
            rom.Partitions.Should().NotBeNull();

            foreach (var partition in rom.Partitions)
            {
                if (partition.Header != null)
                {
                    partition.Header.Magic.Should().Be("NCCH");
                    if (partition.RomFs != null)
                    {
                        partition.RomFs.Header.Should().NotBeNull();
                        partition.RomFs.Header.Magic.Should().Be("IVFC");
                        partition.RomFs.Header.MagicNumber.Should().Be(0x10000);
                    }
                }
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task ExeFsHashesValid(string filename)
        {
            using var rom = new ThreeDsRom();
            await rom.OpenFile(filename);
            rom.Partitions.Should().NotBeNull();

            foreach (var partition in rom.Partitions)
            {
                if (partition.ExeFs != null)
                {
                    partition.ExeFs.AreAllHashesValid().Should().Be(true);
                }
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task ExtractRomFsFiles(string filename)
        {
            var progressReportToken = new ProgressReportToken();

            using var rom = new ThreeDsRom();

            await rom.OpenFile(filename);
            var extractionTask = rom.ExtractFiles("./extracted-" + Path.GetFileName(filename), progressReportToken);

            //// Awaiting the task and handling the progressReportToken makes everything wait on Debug.WriteLine, slowing things down a lot
            //// So we asynchronously poll
            //while (!extractionTask.IsCompleted && !extractionTask.IsFaulted)
            //{
            //    Debug.WriteLine("Extraction progress: " + Math.Round(progressReportToken.Progress * 100, 2).ToString());
            //    await Task.Delay(200);
            //}

            await extractionTask;

            Debug.WriteLine("Extraction complete!");
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task VerifyFileSystemInterface(string filename)
        {
            using var rom = new ThreeDsRom();
            await rom.OpenFile(filename);

            var romAsProvider = rom.FileSystem;
            var files = romAsProvider.GetFiles("/", "*", false);
            foreach (var file in files)
            {
                romAsProvider.FileExists(file).Should().BeTrue("File '" + file + "' should exist");
            }

            var directories = romAsProvider.GetDirectories("/", false);
            foreach (var dir in directories)
            {
                romAsProvider.DirectoryExists(dir).Should().BeTrue("File '" + dir + "' should exist");
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task CanRebuildRomfs(string filename)
        {
            using var originalRom = new ThreeDsRom();
            await originalRom.OpenFile(filename);

            for (int i = 0; i < originalRom.Partitions.Length; i++)
            {
                var partition = originalRom.Partitions[i]?.RomFs;
                if (partition != null)
                {
                    var romFsDirName = "/" + originalRom.GetRomFsDirectoryName(i);
                    using var newRom = new ThreeDsRom(await RomFs.Build(romFsDirName, originalRom.FileSystem), i);
                    await AssertDirectoriesEqual(romFsDirName, originalRom.FileSystem, romFsDirName, newRom.FileSystem);
                }
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task CanRebuildExefs(string filename)
        {
            using var originalRom = new ThreeDsRom();
            await originalRom.OpenFile(filename);

            for (int i = 0; i < originalRom.Partitions.Length; i++)
            {
                var exefs = originalRom.Partitions[i]?.ExeFs;
                if (exefs != null)
                {
                    var exeFsDirName = "/" + ThreeDsRom.GetExeFsDirectoryName(i);
                    using var data = new BinaryFile(exefs.ToByteArray());
                    using var newRom = new ThreeDsRom(await ExeFs.Load(data), i);
                    await AssertDirectoriesEqual(exeFsDirName, originalRom.FileSystem, exeFsDirName, newRom.FileSystem);
                }
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task CanRebuildExheader(string filename)
        {
            using var originalRom = new ThreeDsRom();
            await originalRom.OpenFile(filename);

            for (int i = 0; i < originalRom.Partitions.Length; i++)
            {
                if (originalRom.Partitions[i]?.ExHeader != null)
                {
                    var exheader = originalRom.Partitions[i].ExHeader;
                    var exheaderData = exheader.ToByteArray();
                    using var exheaderBinary = new BinaryFile(exheaderData);
                    var newExheader = await NcchExtendedHeader.Load(exheaderBinary);

                    newExheader.Should().NotBeNull();
                    newExheader.Should().BeEquivalentTo(exheader, $"because the exheader in partition {i} should have been rebuilt correctly");
                }
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task CanRebuildNcchPartitions(string filename)
        {
            using var originalRom = new ThreeDsRom();
            await originalRom.OpenFile(filename);

            var originalRomFs = originalRom.FileSystem;

            for (int i = 0; i < originalRom.Partitions.Length; i++)
            {
                if (originalRom.Partitions[i]?.Header != null)
                {
                    var romFsDirName = "/" + originalRom.GetRomFsDirectoryName(i);
                    var exeFsDirName = "/" + ThreeDsRom.GetExeFsDirectoryName(i);
                    var headerFilename = "/" + ThreeDsRom.GetHeaderFileName(i);
                    var exHeaderFilename = "/" + ThreeDsRom.GetExHeaderFileName(i);
                    var plainRegionFilename = "/" + ThreeDsRom.GetPlainRegionFileName(i);
                    var logoFilename = "/" + ThreeDsRom.GetLogoFileName(i);
                    if (!originalRomFs.FileExists(exHeaderFilename))
                    {
                        exHeaderFilename = null;
                    }
                    if (!originalRomFs.DirectoryExists(romFsDirName))
                    {
                        romFsDirName = null;
                    }
                    if (!originalRomFs.DirectoryExists(exeFsDirName))
                    {
                        exeFsDirName = null;
                    }
                    if (!originalRomFs.DirectoryExists(plainRegionFilename))
                    {
                        plainRegionFilename = null;
                    }
                    if (!originalRomFs.DirectoryExists(logoFilename))
                    {
                        logoFilename = null;
                    }

                    var tempFilename = "ncch-rebuild-" + Path.GetFileName(filename) + ".cxi";
                    try
                    {
                        using var newPartition = await NcchPartition.Build(headerFilename, exHeaderFilename, exeFsDirName, romFsDirName, plainRegionFilename, logoFilename, originalRom.FileSystem);
                        using var savedPartitionStream = new FileStream(tempFilename, FileMode.OpenOrCreate);
                        using var savedPartitionFile = new BinaryFile(savedPartitionStream);
                        long fileSize = (long)Math.Pow(2, Math.Ceiling(Math.Log(newPartition.Header.RomFsSize * 0x200) / Math.Log(2)));
                        savedPartitionFile.SetLength(fileSize);
                        await newPartition.WriteBinary(savedPartitionFile);

                        using var rebuiltPartition = await NcchPartition.Load(savedPartitionFile);

                        using var newRom = new ThreeDsRom(rebuiltPartition, i);
                        if (romFsDirName != null)
                        {
                            await AssertDirectoriesEqual(romFsDirName, originalRom.FileSystem, romFsDirName, newRom.FileSystem);
                        }
                        if (exeFsDirName != null)
                        {
                            await AssertDirectoriesEqual(exeFsDirName, originalRom.FileSystem, exeFsDirName, newRom.FileSystem);
                        }

                        if (exHeaderFilename != null)
                        {
                            var originalFile = originalRom.FileSystem.ReadAllBytes(exHeaderFilename);
                            var newFile = newRom.FileSystem.ReadAllBytes(exHeaderFilename);
                            UnsafeCompare(originalFile, newFile).Should().BeTrue();
                        }
                        if (plainRegionFilename != null)
                        {
                            var originalFile = originalRom.FileSystem.ReadAllBytes(plainRegionFilename);
                            var newFile = newRom.FileSystem.ReadAllBytes(plainRegionFilename);
                            UnsafeCompare(originalFile, newFile).Should().BeTrue();
                        }
                        if (logoFilename != null)
                        {
                            var originalFile = originalRom.FileSystem.ReadAllBytes(logoFilename);
                            var newFile = newRom.FileSystem.ReadAllBytes(logoFilename);
                            UnsafeCompare(originalFile, newFile).Should().BeTrue();
                        }
                    }
                    finally
                    {
                        if (File.Exists(tempFilename))
                        {
                            // Comment this line out to keep it around for debugging purposes
                            //File.Delete(tempFilename);
                        }
                    }                   
                }
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task CanRebuildNcsdPartitions(string filename)
        {
            using var originalRom = new ThreeDsRom();
            await originalRom.OpenFile(filename);

            var tempFilename = "ncsd-rebuild-" + Path.GetFileName(filename) + ".3ds";
            try
            {
                await originalRom.Save(tempFilename, CtrRomFormat.Ncsd);

                using var newRom = new ThreeDsRom();
                await newRom.OpenFile(tempFilename);

                for (int i = 0; i < originalRom.Partitions.Length; i++)
                {
                    if (originalRom.Partitions[i]?.Header != null)
                    {
                        newRom.Partitions.Length.Should().BeGreaterThan(i);
                        newRom.Partitions[i].Should().NotBeNull();
                        newRom.Partitions[i].Header.Should().NotBeNull();

                        await AssertPartitionsEqual(originalRom, i, newRom, i);
                    }
                }
            }
            finally
            {
                if (File.Exists(tempFilename))
                {
                    File.Delete(tempFilename);
                }
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task CanExtractNcchPartitions(string filename)
        {
            using var originalRom = new ThreeDsRom();
            await originalRom.OpenFile(filename);

            var extractedCount = 0;
            for (int i = 0; i < originalRom.Partitions.Length; i++)
            {
                var partition = originalRom.Partitions[i];
                if (partition?.Header != null)
                {
                    partition.RawData.Should().NotBeNull();

                    var tempFilename = "ncch-extract-" + Path.GetFileName(filename) + "." + i + ".cxi";
                    try
                    {
                        await File.WriteAllBytesAsync(tempFilename, await partition.RawData!.ReadArrayAsync(), TestContext.Current.CancellationToken);

                        using var extractedRom = new ThreeDsRom();
                        await extractedRom.OpenFile(tempFilename);

                        extractedRom.Partitions.Should().NotBeNullOrEmpty();
                        extractedRom.Partitions[0]?.Header.Should().NotBeNull();
                        extractedRom.Partitions[0]!.Header!.Magic.Should().Be("NCCH");

                        await AssertPartitionsEqual(originalRom, i, extractedRom, 0);

                        extractedCount++;
                    }
                    finally
                    {
                        if (File.Exists(tempFilename))
                        {
                            File.Delete(tempFilename);
                        }
                    }
                }
            }

            extractedCount.Should().BeGreaterThan(0);
        }

        [Fact]
        public async Task SaveCiaThrowsInvalidOperationExceptionWhenNoPartitions()
        {
            using var rom = new ThreeDsRom();
            Func<Task> act = () => rom.Save("test.cia", CtrRomFormat.Cia);
            await act.Should().ThrowAsync<InvalidOperationException>();
        }

        [Fact]
        public async Task CanBuildCiaFromDirectory()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "DotNet3dsToolkit.Tests", Guid.NewGuid().ToString());
            var ciaPath = Path.Combine(tempDir, "test.cia");
            var repackedCiaPath = Path.Combine(tempDir, "repacked.cia");
            Directory.CreateDirectory(tempDir);

            try
            {
                var romDir = Path.Combine(tempDir, "rom");
                var romFsDir = Path.Combine(romDir, "RomFS");
                Directory.CreateDirectory(romFsDir);
                var helloBytes = new byte[4096];
                System.Text.Encoding.UTF8.GetBytes("Hello CIA!").CopyTo(helloBytes, 0);
                await File.WriteAllBytesAsync(Path.Combine(romFsDir, "hello.bin"), helloBytes, TestContext.Current.CancellationToken);

                var headerBytes = new byte[0x200];
                System.Text.Encoding.ASCII.GetBytes("NCCH").CopyTo(headerBytes, 0x100);
                BitConverter.GetBytes(0x0004000000123400L).CopyTo(headerBytes, 0x108); // PartitionId
                BitConverter.GetBytes((short)0x3031).CopyTo(headerBytes, 0x110); // MakerCode
                BitConverter.GetBytes((short)2).CopyTo(headerBytes, 0x112); // Version
                BitConverter.GetBytes(0x0004000000123400L).CopyTo(headerBytes, 0x118); // ProgramId
                System.Text.Encoding.ASCII.GetBytes("CTR-P-TEST").CopyTo(headerBytes, 0x150);
                await File.WriteAllBytesAsync(Path.Combine(romDir, "Header.bin"), headerBytes, TestContext.Current.CancellationToken);

                using (var sourceRom = ThreeDsRom.LoadFromDirectory(romDir))
                {
                    await sourceRom.Save(ciaPath, CtrRomFormat.Cia);
                }

                using var loadedCiaRom = new ThreeDsRom();
                await loadedCiaRom.OpenFile(ciaPath);
                loadedCiaRom.Partitions.Should().HaveCount(1);
                loadedCiaRom.FileSystem.FileExists("/RomFS/hello.bin").Should().BeTrue();
                UnsafeCompare(loadedCiaRom.FileSystem.ReadAllBytes("/RomFS/hello.bin"), helloBytes).Should().BeTrue();

                using var ciaBinary = new BinaryFile(ciaPath);
                using var ciaFile = await CiaFile.Load(ciaBinary);
                ciaFile.CiaHeader.ArchiveHeaderSize.Should().Be(0x2020);
                ciaFile.CiaHeader.CertificateChainSize.Should().Be(CiaFile.DefaultCertificateChainSize);
                ciaFile.CiaHeader.TicketSize.Should().Be(CiaFile.DefaultTicketSize);
                ciaFile.CiaHeader.ContentIndex[0].Should().Be(0x80);
                ciaFile.TmdMetadata.TitleId.Should().Be(0x0004000000123400L);
                ciaFile.TmdMetadata.TitleVersion.Should().Be(2);
                ciaFile.TmdMetadata.ContentCount.Should().Be(1);
                ciaFile.TmdMetadata.ContentChunkRecords.Should().HaveCount(1);
                ciaFile.TmdMetadata.ContentChunkRecords[0].ContentIndex.Should().Be(0);
                ciaFile.TmdMetadata.ContentChunkRecords[0].ContentType.Should().Be(0);

                // Verify CIA-to-CIA repacking preserves metadata and content
                await loadedCiaRom.Save(repackedCiaPath, CtrRomFormat.Cia);
                using var repackedRom = new ThreeDsRom();
                await repackedRom.OpenFile(repackedCiaPath);
                await AssertPartitionsEqual(loadedCiaRom, 0, repackedRom, 0);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
        }

        [Theory]
        [MemberData(nameof(NcsdTestData))]
        [MemberData(nameof(CiaTestData))]
        public async Task CanBuildCiaFromRom(string filename)
        {
            using var originalRom = new ThreeDsRom();
            await originalRom.OpenFile(filename);

            var tempFilename = "cia-rebuild-" + Path.GetFileName(filename) + ".cia";
            try
            {
                await originalRom.Save(tempFilename, CtrRomFormat.Cia);

                using var newRom = new ThreeDsRom();
                await newRom.OpenFile(tempFilename);

                var ciaPartitionIndex = 0;
                for (int i = 0; i < originalRom.Partitions.Length; i++)
                {
                    if (originalRom.Partitions[i]?.Header != null)
                    {
                        if (i == 6 || i == 7)
                        {
                            // Cartridge update partitions are not included in CIAs
                            continue;
                        }

                        newRom.Partitions.Length.Should().BeGreaterThan(ciaPartitionIndex);
                        newRom.Partitions[ciaPartitionIndex].Should().NotBeNull();
                        newRom.Partitions[ciaPartitionIndex].Header.Should().NotBeNull();

                        await AssertPartitionsEqual(originalRom, i, newRom, ciaPartitionIndex);
                        ciaPartitionIndex++;
                    }
                }

                ciaPartitionIndex.Should().BeGreaterThan(0);
            }
            finally
            {
                if (File.Exists(tempFilename))
                {
                    File.Delete(tempFilename);
                }
            }
        }

        private async Task AssertPartitionsEqual(ThreeDsRom rom1, int partitionIndex1, ThreeDsRom rom2, int partitionIndex2)
        {
            var romFsDir1 = "/" + rom1.GetRomFsDirectoryName(partitionIndex1);
            var romFsDir2 = "/" + rom2.GetRomFsDirectoryName(partitionIndex2);
            if (rom1.FileSystem.DirectoryExists(romFsDir1))
            {
                await AssertDirectoriesEqual(romFsDir1, rom1.FileSystem, romFsDir2, rom2.FileSystem);
            }

            var exeFsDir1 = "/" + ThreeDsRom.GetExeFsDirectoryName(partitionIndex1);
            var exeFsDir2 = "/" + ThreeDsRom.GetExeFsDirectoryName(partitionIndex2);
            if (rom1.FileSystem.DirectoryExists(exeFsDir1))
            {
                await AssertDirectoriesEqual(exeFsDir1, rom1.FileSystem, exeFsDir2, rom2.FileSystem);
            }

            var fileGetters = new Func<int, string>[]
            {
                ThreeDsRom.GetExHeaderFileName,
                ThreeDsRom.GetPlainRegionFileName,
                ThreeDsRom.GetLogoFileName,
            };

            foreach (var getFileName in fileGetters)
            {
                var file1 = "/" + getFileName(partitionIndex1);
                var file2 = "/" + getFileName(partitionIndex2);
                if (rom1.FileSystem.FileExists(file1))
                {
                    var data1 = rom1.FileSystem.ReadAllBytes(file1);
                    var data2 = rom2.FileSystem.ReadAllBytes(file2);
                    UnsafeCompare(data1, data2).Should().BeTrue();
                }
            }
        }

        private async Task AssertDirectoriesEqual(string directory1, CtrFileSystem fileSystem1, string directory2, CtrFileSystem filesystem2)
        {
            // Assume directory1 is good. It's sourced by a regular, non-rebuilt ROM, which should be covered by its own tests.
            await fileSystem1.GetFiles(directory1, "*", false).RunAsyncForEach(async file =>
            {
                var rootChangeRegex = new Regex("^" + Regex.Escape(directory1));
                var otherFile = rootChangeRegex.Replace(file, directory2);

                var data1 = await fileSystem1.GetFileReference(file).ReadArrayAsync();
                var data2 = await filesystem2.GetFileReference(otherFile).ReadArrayAsync();

                data1.Length.Should().Be(data2.Length, $"because file '{file}' should have the same size as file '{otherFile}' in both directories");

                UnsafeCompare(data1, data2).Should().BeTrue($"because file '{file}' should have the same contents as '{otherFile}'");
            });
        }

        // Source: https://stackoverflow.com/a/8808245
        static unsafe bool UnsafeCompare(byte[] a1, byte[] a2)
        {
            if (a1 == a2)
            {
                return true;
            }

            if (a1 == null || a2 == null || a1.Length != a2.Length)
            {
                return false;
            }

            fixed (byte* p1 = a1, p2 = a2)
            {
                byte* x1 = p1, x2 = p2;
                int l = a1.Length;
                for (int i = 0; i < l / 8; i++, x1 += 8, x2 += 8)
                {
                    if (*((long*)x1) != *((long*)x2))
                    {
                        return false;
                    }
                }
                if ((l & 4) != 0)
                {
                    if (*((int*)x1) != *((int*)x2))
                    {
                        return false;
                    }
                    x1 += 4;
                    x2 += 4;
                }
                if ((l & 2) != 0)
                {
                    if (*((short*)x1) != *((short*)x2))
                    {
                        return false;
                    }
                    x1 += 2;
                    x2 += 2;
                }
                if ((l & 1) != 0)
                {
                    if (*((byte*)x1) != *((byte*)x2)) return false;
                }
                return true;
            }
        }
    }
}
