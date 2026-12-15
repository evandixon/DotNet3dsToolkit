using SkyEditor.IO;
using SkyEditor.IO.Binary;
using SkyEditor.Utilities.AsyncFor;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SkyEditor.CtrToolkit.Ctr
{
    public class NcsdFile : INcchPartitionContainer, IDisposable
    {
        private const int MediaUnitSize = 0x200;

        public static async Task<bool> IsNcsd(IReadOnlyBinaryDataAccessor file)
        {
            try
            {
                if (file.Length < 0x104)
                {
                    return false;
                }

                return await file.ReadStringAsync(0x100, 4, Encoding.ASCII) == "NCSD";
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static async Task<NcsdFile> Load(IReadOnlyBinaryDataAccessor data)
        {
            var header = new CartridgeNcsdHeader(await data.ReadArrayAsync(0, 0x1500));
            var partitions = new NcchPartition[header.Partitions.Length];

            await Task.WhenAll(Enumerable.Range(0, header.Partitions.Length).Select(async i =>
            {
                var partitionStart = (long)header.Partitions[i].Offset * MediaUnitSize;
                var partitionLength = (long)header.Partitions[i].Length * MediaUnitSize;
                partitions[i] = await NcchPartition.Load(data.Slice(partitionStart, partitionLength));
            }));

            return new NcsdFile(header, partitions);
        }

        public NcsdFile(NcsdHeader header, params NcchPartition[] partitions)
        {
            Header = header ?? throw new ArgumentNullException(nameof(partitions));

            if (partitions == null || partitions.Length == 0)
            {
                throw new ArgumentException("Must provider at least one partition", nameof(partitions));
            }

            if (partitions.Length > 8)
            {
                throw new ArgumentException("NCSD files cannot have more than 8 partitions", nameof(partitions));
            }

            Partitions = partitions;
        }

        public NcsdHeader Header { get; set; }

        public NcchPartition[] Partitions { get; set; }

        public bool IsDlcContainer => false;

        public void RecalculateCartridgeSize()
        {
            var romFsFileSizes = Partitions.Sum(p => p.RomFs?.GetTotalFileSize() ?? 0);
            var exeFsFileSizes = Partitions.Sum(p => p.ExeFs?.Files.Values.OfType<ExeFs.ExeFsEntry>().Sum(int (ExeFs.ExeFsEntry f) => f.RawData.Length) ?? 0);
            var totalSize = romFsFileSizes + exeFsFileSizes;
            long cartridgeSize = (long)Math.Pow(2, Math.Ceiling(Math.Log(totalSize * 0x200) / Math.Log(2)));
            var cartridgeSizeInMediaUnits = (cartridgeSize + 0x200 - 1) / 0x200;
            Header.ImageSize = (int)cartridgeSizeInMediaUnits;
        }

        /// <summary>
        /// Writes the current state of the NCSD partition to the given binary data accessor
        /// </summary>
        /// <param name="data">Data accessor to receive the binary data</param>
        /// <param name="progressToken">Optional token for reporting write progress</param>
        public async Task WriteBinary(IBinaryDataAccessor data, ProgressReportToken? progressToken = null)
        {
            long totalEstimatedBytes = 0;
            if (progressToken != null)
            {
                for (int i = 0; i < Partitions.Length; i++)
                {
                    if (Partitions[i] != null)
                    {
                        totalEstimatedBytes += 0x4000L + (Partitions[i]!.RomFs?.Data?.Length ?? 0);
                    }
                }
            }

            long completedEstimatedBytes = 0;
            long offset = 0x4000;
            var partitionHeaders = new List<NcsdPartitionInfo>();
            for (int i = 0; i < Partitions.Length; i++)
            {
                if (Partitions[i] != null)
                {
                    var partition = Partitions[i]!;
                    long partitionEstimatedBytes = 0x4000L + (partition.RomFs?.Data?.Length ?? 0);
                    ProgressReportToken? partitionToken = null;
                    if (progressToken != null && totalEstimatedBytes > 0)
                    {
                        var baseBytes = completedEstimatedBytes;
                        partitionToken = new ProgressReportToken();
                        partitionToken.ProgressChanged += (_, _) =>
                        {
                            var partitionProgress = partitionToken.IsIndeterminate
                                ? 0f
                                : Math.Min(1f, Math.Max(0f, partitionToken.Progress));
                            var currentBytes = baseBytes + (partitionProgress * partitionEstimatedBytes);
                            progressToken.IsIndeterminate = false;
                            progressToken.Progress = Math.Min(1f, currentBytes / totalEstimatedBytes);
                        };
                    }

                    var bytesWritten = await partition.WriteBinary(data.Slice(offset, data.Length - offset), partitionToken);
                    completedEstimatedBytes += partitionEstimatedBytes;
                    partitionHeaders.Add(new NcsdPartitionInfo
                    {
                        CryptType = 0,
                        Length = (int)((bytesWritten + 0x200 - 1) / 0x200),
                        Offset = (int)((offset + 0x200 - 1) / 0x200)
                    });
                    offset += bytesWritten + (0x200 - (bytesWritten % 0x200));
                }
                else
                {
                    partitionHeaders.Add(new NcsdPartitionInfo
                    {
                        CryptType = 0,
                        Length = 0,
                        Offset = 0
                    });
                }
            }

            Header.Partitions = partitionHeaders.ToArray();

            var headerData = Header.ToByteArray();
            await data.WriteAsync(0, headerData);
            await data.WriteAsync(headerData.Length, Enumerable.Repeat<byte>(0xFF, 0x4000 - headerData.Length).ToArray());

            if (progressToken != null)
            {
                progressToken.Progress = 1.0f;
                progressToken.IsCompleted = true;
            }
        }

        public void Dispose()
        {
            if (Partitions != null)
            {
                foreach (var partition in Partitions)
                {
                    partition?.Dispose();
                }
            }
        }
    }
}
