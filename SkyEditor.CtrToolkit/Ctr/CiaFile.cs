using SkyEditor.IO;
using SkyEditor.IO.Binary;
using SkyEditor.Utilities.AsyncFor;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace SkyEditor.CtrToolkit.Ctr
{
    public class CiaFile : INcchPartitionContainer, IDisposable
    {
        public const int DefaultCertificateChainSize = 0xA00;
        public const int DefaultTicketSize = 0x350;

        public static Task<bool> IsCia(BinaryFile file)
        {
            // To-do: look at the actual data
            return Task.FromResult(file.Filename?.ToLower()?.EndsWith(".cia") ?? false);
        }

        public static async Task<CiaFile> Load(IReadOnlyBinaryDataAccessor data)
        {
            var file = new CiaFile(data);
            await file.Initalize();
            return file;
        }

        public static byte[] CreateDefaultTicket(long titleId, short titleVersion)
        {
            var ticket = new byte[DefaultTicketSize];

            // Signature type: RSA_2048 SHA256 (0x00010004 big-endian)
            ticket[0] = 0x00;
            ticket[1] = 0x01;
            ticket[2] = 0x00;
            ticket[3] = 0x04;

            // Signature issuer at 0x140
            var issuer = Encoding.ASCII.GetBytes("Root-CA00000003-XS0000000c");
            Array.Copy(issuer, 0, ticket, 0x140, issuer.Length);

            // Ticket version at 0x140 + 0x7C = 0x1BC
            ticket[0x1BC] = 0x01;

            // TitleId at 0x140 + 0x9C = 0x1DC (big-endian)
            for (int i = 0; i < 8; i++)
            {
                ticket[0x1DC + i] = (byte)(titleId >> ((7 - i) * 8));
            }

            // Ticket title version at 0x140 + 0xA6 = 0x1E6 (big-endian)
            ticket[0x1E6] = (byte)(titleVersion >> 8);
            ticket[0x1E7] = (byte)titleVersion;

            return ticket;
        }

        public CiaFile(IReadOnlyBinaryDataAccessor data)
        {
            CiaData = data ?? throw new ArgumentNullException(nameof(data));
        }

        public CiaFile(CiaHeader header, TmdMetadata tmdMetadata, byte[] certificateChain, byte[] ticket, byte[]? meta, params NcchPartition[] partitions)
        {
            CiaHeader = header ?? throw new ArgumentNullException(nameof(header));
            TmdMetadata = tmdMetadata ?? throw new ArgumentNullException(nameof(tmdMetadata));
            CertificateChain = certificateChain ?? throw new ArgumentNullException(nameof(certificateChain));
            Ticket = ticket ?? throw new ArgumentNullException(nameof(ticket));
            Meta = meta;
            if (partitions == null || partitions.Length == 0)
            {
                throw new ArgumentException("Must provide at least one partition", nameof(partitions));
            }
            Partitions = partitions;
            IsDlcContainer = TmdMetadata.TitleId >> 32 == 0x0004008C;
        }

        public async Task Initalize()
        {
            if (CiaData == null)
            {
                throw new InvalidOperationException("CiaData is not initialized.");
            }

            var headerSize = await CiaData.ReadInt32Async(0);
            CiaHeader = new CiaHeader(await CiaData.ReadArrayAsync(0, headerSize));

            var certOffset = BitMath.Align(headerSize, 64);
            var ticketOffset = BitMath.Align(certOffset + CiaHeader.CertificateChainSize, 64);
            var tmdOffset = BitMath.Align(ticketOffset + CiaHeader.TicketSize, 64);
            var contentOffset = BitMath.Align(tmdOffset + CiaHeader.TmdFileSize, 64);
            var metaOffset = BitMath.Align(contentOffset + CiaHeader.ContentSize, 64);

            CertificateChain = await CiaData.ReadArrayAsync(certOffset, CiaHeader.CertificateChainSize);
            Ticket = await CiaData.ReadArrayAsync(ticketOffset, CiaHeader.TicketSize);
            TmdMetadata = await TmdMetadata.Load(CiaData.Slice(tmdOffset, CiaHeader.TmdFileSize));
            if (CiaHeader.MetaSize > 0)
            {
                Meta = await CiaData.ReadArrayAsync(metaOffset, CiaHeader.MetaSize);
            }

            Partitions = new NcchPartition[TmdMetadata.ContentChunkRecords.Length];
            long partitionStart = contentOffset;
            for (var i = 0; i < TmdMetadata.ContentChunkRecords.Length; i++)
            {
                var chunkRecord = TmdMetadata.ContentChunkRecords[i];
                var partitionLength = chunkRecord.ContentSize;
                int contentIndex = chunkRecord.ContentIndex;

                Partitions[i] = await NcchPartition.Load(CiaData.Slice(partitionStart, partitionLength));

                partitionStart += partitionLength;
            }

            IsDlcContainer = TmdMetadata.TitleId >> 32 == 0x0004008C;
        }

        private IReadOnlyBinaryDataAccessor? CiaData { get; set; }

        public CiaHeader CiaHeader { get; private set; } = default!;

        public byte[] CertificateChain { get; private set; } = Array.Empty<byte>();

        public byte[] Ticket { get; private set; } = Array.Empty<byte>();

        public TmdMetadata TmdMetadata { get; private set; } = default!;

        public byte[]? Meta { get; private set; }

        public NcchPartition[] Partitions { get; private set; } = default!;

        public bool IsDlcContainer { get; private set; }

        /// <summary>
        /// Writes the current state of the CIA file to the given binary data accessor.
        /// </summary>
        /// <param name="data">Data accessor to receive the binary data</param>
        /// <param name="progressToken">Optional token for reporting write progress</param>
        /// <returns>The total length in bytes of the written CIA file</returns>
        public async Task<long> WriteBinary(IBinaryDataAccessor data, ProgressReportToken? progressToken = null)
        {
            if (Partitions == null || Partitions.Length == 0)
            {
                throw new InvalidOperationException("Cannot write CIA without at least one partition.");
            }

            var existingChunks = TmdMetadata.ContentChunkRecords;
            var chunkRecords = new TmdMetadata.ContentChunk[Partitions.Length];
            CiaHeader.ContentIndex = new byte[CiaHeader.ArchiveHeaderSize - 0x20];

            for (int i = 0; i < Partitions.Length; i++)
            {
                short contentIndex = (existingChunks != null && i < existingChunks.Length)
                    ? existingChunks[i].ContentIndex
                    : (short)i;
                int contentId = (existingChunks != null && i < existingChunks.Length)
                    ? existingChunks[i].ContentId
                    : i;

                CiaHeader.SetContentIndex(contentIndex);
                chunkRecords[i] = new TmdMetadata.ContentChunk
                {
                    ContentId = contentId,
                    ContentIndex = contentIndex,
                    ContentType = 0, // Decrypted
                    ContentSize = 0,
                    Hash = new byte[0x20]
                };
            }

            TmdMetadata.ContentChunkRecords = chunkRecords;
            TmdMetadata.ContentCount = (short)chunkRecords.Length;

            long headerSize = CiaHeader.ArchiveHeaderSize;
            long certOffset = BitMath.Align(headerSize, 64);
            long ticketOffset = BitMath.Align(certOffset + CertificateChain.Length, 64);
            long tmdSize = TmdMetadata.GetSerializedSize();
            long tmdOffset = BitMath.Align(ticketOffset + Ticket.Length, 64);
            long contentOffset = BitMath.Align(tmdOffset + tmdSize, 64);

            long totalEstimatedBytes = 0;
            if (progressToken != null)
            {
                for (int i = 0; i < Partitions.Length; i++)
                {
                    totalEstimatedBytes += 0x4000L + (Partitions[i]?.RomFs?.Data?.Length ?? 0);
                }
            }

            long completedEstimatedBytes = 0;
            long partitionOffset = contentOffset;
            for (int i = 0; i < Partitions.Length; i++)
            {
                var partition = Partitions[i] ?? throw new InvalidOperationException($"Partition {i} is null.");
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
                        progressToken.Progress = Math.Min(0.95f, 0.95f * (currentBytes / totalEstimatedBytes));
                    };
                }

                var bytesWritten = await partition.WriteBinary(data.Slice(partitionOffset, data.Length - partitionOffset), partitionToken).ConfigureAwait(false);
                completedEstimatedBytes += partitionEstimatedBytes;

                var hash = await ComputeSha256Async(data.Slice(partitionOffset, bytesWritten)).ConfigureAwait(false);
                chunkRecords[i].ContentSize = bytesWritten;
                chunkRecords[i].Hash = hash;

                partitionOffset += bytesWritten;
            }

            long contentSize = partitionOffset - contentOffset;
            long totalLength = partitionOffset;

            if (Meta != null && Meta.Length > 0)
            {
                long metaOffset = BitMath.Align(partitionOffset, 64);
                await WriteZeroPaddingAsync(data, partitionOffset, metaOffset - partitionOffset).ConfigureAwait(false);
                await data.WriteAsync(metaOffset, Meta).ConfigureAwait(false);
                totalLength = metaOffset + Meta.Length;
            }

            var tmdBytes = TmdMetadata.ToByteArray();

            CiaHeader.CertificateChainSize = CertificateChain.Length;
            CiaHeader.TicketSize = Ticket.Length;
            CiaHeader.TmdFileSize = tmdBytes.Length;
            CiaHeader.MetaSize = Meta?.Length ?? 0;
            CiaHeader.ContentSize = contentSize;

            var headerBytes = CiaHeader.ToByteArray();
            await data.WriteAsync(0, headerBytes).ConfigureAwait(false);
            await WriteZeroPaddingAsync(data, headerBytes.Length, certOffset - headerBytes.Length).ConfigureAwait(false);

            await data.WriteAsync(certOffset, CertificateChain).ConfigureAwait(false);
            await WriteZeroPaddingAsync(data, certOffset + CertificateChain.Length, ticketOffset - (certOffset + CertificateChain.Length)).ConfigureAwait(false);

            await data.WriteAsync(ticketOffset, Ticket).ConfigureAwait(false);
            await WriteZeroPaddingAsync(data, ticketOffset + Ticket.Length, tmdOffset - (ticketOffset + Ticket.Length)).ConfigureAwait(false);

            await data.WriteAsync(tmdOffset, tmdBytes).ConfigureAwait(false);
            await WriteZeroPaddingAsync(data, tmdOffset + tmdBytes.Length, contentOffset - (tmdOffset + tmdBytes.Length)).ConfigureAwait(false);

            if (progressToken != null)
            {
                progressToken.Progress = 1.0f;
                progressToken.IsCompleted = true;
            }

            return totalLength;
        }

        private static async Task<byte[]> ComputeSha256Async(IReadOnlyBinaryDataAccessor data)
        {
            const int bufferSize = 1024 * 1024;
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (long offset = 0; offset < data.Length; offset += bufferSize)
            {
                int length = (int)Math.Min(bufferSize, data.Length - offset);
                var block = await data.ReadArrayAsync(offset, length).ConfigureAwait(false);
                hasher.AppendData(block, 0, block.Length);
            }
            return hasher.GetHashAndReset();
        }

        private static async Task WriteZeroPaddingAsync(IBinaryDataAccessor data, long offset, long length)
        {
            if (length > 0)
            {
                await data.WriteAsync(offset, new byte[length]).ConfigureAwait(false);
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
