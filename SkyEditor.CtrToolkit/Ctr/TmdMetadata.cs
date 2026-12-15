using SkyEditor.IO.Binary;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace SkyEditor.CtrToolkit.Ctr
{
    public class TmdMetadata
    {
        public static async Task<TmdMetadata> Load(IReadOnlyBinaryDataAccessor data)
        {
            var tmd = new TmdMetadata(data);
            await tmd.Initalize();
            return tmd;
        }

        public TmdMetadata()
        {
            SignatureType = 0x010004;
            Signature = new byte[0x100];
            SignatureIssuer = new byte[0x40];
            var issuer = Encoding.ASCII.GetBytes("Root-CA00000003-CP0000000b");
            Array.Copy(issuer, SignatureIssuer, issuer.Length);
            Version = 1;
            Reserved3 = new byte[0x31];
            ContentInfoRecordsHash = new byte[0x20];
            ContentInfoRecords = new ContentInfo[64];
            for (int i = 0; i < ContentInfoRecords.Length; i++)
            {
                ContentInfoRecords[i] = new ContentInfo
                {
                    NextRecordsHash = new byte[0x20]
                };
            }
            ContentChunkRecords = Array.Empty<ContentChunk>();
        }

        public TmdMetadata(IReadOnlyBinaryDataAccessor tmdData)
        {
            TmdData = tmdData ?? throw new ArgumentNullException(nameof(tmdData));
        }

        private static (int SignatureLength, int SignaturePadding) GetSignatureFormat(int signatureType)
        {
            return signatureType switch
            {
                0x010000 => (0x200, 0x3C), // RSA_4096 SHA1 (Unused for 3DS)
                0x010001 => (0x100, 0x3C), // RSA_2048 SHA1 (Unused for 3DS)
                0x010002 => (0x3C, 0x40),  // Elliptic Curve with SHA1 (Unused for 3DS)
                0x010003 => (0x200, 0x3C), // RSA_4096 SHA256
                0x010004 => (0x100, 0x3C), // RSA_2048 SHA256
                0x010005 => (0x3C, 0x40),  // ECDSA with SHA256
                _ => throw new NotSupportedException("Signature type " + signatureType + " not supported"),
            };
        }

        private async Task Initalize()
        {
            if (TmdData == null)
            {
                throw new InvalidOperationException("TmdData is not initialized.");
            }

            SignatureType = await TmdData.ReadInt32BigEndianAsync(0);
            var (signatureLength, signaturePadding) = GetSignatureFormat(SignatureType);

            Signature = await TmdData.ReadArrayAsync(4, signatureLength);

            var afterSignatureOffset = signatureLength + signaturePadding + 4;
            SignatureIssuer = await TmdData.ReadArrayAsync(afterSignatureOffset + 0, 0x40);
            Version = await TmdData.ReadByteAsync(afterSignatureOffset + 0x40);
            CaCrlVersion = await TmdData.ReadByteAsync(afterSignatureOffset + 0x41);
            SignerCrlVersion = await TmdData.ReadByteAsync(afterSignatureOffset + 0x42);
            Reserved1 = await TmdData.ReadByteAsync(afterSignatureOffset + 0x43);
            SystemVersion = await TmdData.ReadInt64BigEndianAsync(afterSignatureOffset + 0x44);
            TitleId = await TmdData.ReadInt64BigEndianAsync(afterSignatureOffset + 0x4C);
            TitleType = await TmdData.ReadInt32BigEndianAsync(afterSignatureOffset + 0x54);
            GroupId = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0x58);
            SaveDataSize = await TmdData.ReadInt32BigEndianAsync(afterSignatureOffset + 0x5A);


            SrlPrivateSaveDataSize = await TmdData.ReadInt32BigEndianAsync(afterSignatureOffset + 0x5E);
            Reserved2 = await TmdData.ReadInt32BigEndianAsync(afterSignatureOffset + 0x62);
            SrlFlag = await TmdData.ReadByteAsync(afterSignatureOffset + 0x66);
            Reserved3 = await TmdData.ReadArrayAsync(afterSignatureOffset + 0x67, 0x31);
            AccessRights = await TmdData.ReadInt32BigEndianAsync(afterSignatureOffset + 0x98);
            TitleVersion = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0x9C);
            ContentCount = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0x9E);
            BootContent = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0xA0);
            Padding = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0xA2);
            ContentInfoRecordsHash = await TmdData.ReadArrayAsync(afterSignatureOffset + 0xA4, 0x20);

            var contentInfos = new List<ContentInfo>();
            for (int i = 0; i < 64; i++)
            {
                contentInfos.Add(new ContentInfo
                {
                    ContentIndexOffset = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0xC4 + (i * 0x24) + 0),
                    ContentCommandCount = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0xC4 + (i * 0x24) + 2),
                    NextRecordsHash = await TmdData.ReadArrayAsync(afterSignatureOffset + 0xC4 + (i * 0x24) + 4, 0x20)
                });
            }
            ContentInfoRecords = contentInfos.ToArray();

            var contentChunks = new List<ContentChunk>();
            for (int i = 0; i < ContentCount; i++)
            {
                contentChunks.Add(new ContentChunk
                {
                    ContentId = await TmdData.ReadInt32BigEndianAsync(afterSignatureOffset + 0x9C4 + (i * 0x30) + 0),
                    ContentIndex = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0x9C4 + (i * 0x30) + 4),
                    ContentType = await TmdData.ReadInt16BigEndianAsync(afterSignatureOffset + 0x9C4 + (i * 0x30) + 6),
                    ContentSize = await TmdData.ReadInt64BigEndianAsync(afterSignatureOffset + 0x9C4 + (i * 0x30) + 8),
                    Hash = await TmdData.ReadArrayAsync(afterSignatureOffset + 0x9C4 + (i * 0x30) + 0x10, 0x20),
                });
            }
            ContentChunkRecords = contentChunks.ToArray();
        }

        private IReadOnlyBinaryDataAccessor? TmdData { get; set; }

        public int SignatureType { get; set; } // index: 0, size: 4

        public byte[] Signature { get; set; } = default!; // index: 4, size varies (X). Includes padding to align to nearest 0x40

        public byte[] SignatureIssuer { get; set; } = default!; // Index: X + 0x00, size: 0x40

        public byte Version { get; set; } // Index: X + 0x40, size: 1

        public byte CaCrlVersion { get; set; } // Index: X + 0x41, size: 1

        public byte SignerCrlVersion { get; set; } // Index: X + 0x42, size: 1

        public byte Reserved1 { get; set; } // Index: X + 0x43, size: 1

        public long SystemVersion { get; set; } // Index: X + 0x44, size: 8

        public long TitleId { get; set; } // Index: X + 0x4C, size: 8

        public int TitleType { get; set; } // Index: X + 0x54, size: 4

        public short GroupId { get; set; } // Index: X + 0x58, size: 2

        /// <summary>
        /// Save data size, in bytes 
        /// </summary>
        public int SaveDataSize { get; set; } // Index: X + 0x5A, size: 4

        /// <summary>
        /// SRL Private save data size, in bytes
        /// </summary>
        public int SrlPrivateSaveDataSize { get; set; } // Index: X + 0x5E, size: 4

        public int Reserved2 { get; set; } // Index: X + 0x62, size: 4

        public byte SrlFlag { get; set; } // Index: X + 0x66, size: 1

        public byte[] Reserved3 { get; set; } = default!; // Index: X + 0x67, size: 0x31

        public int AccessRights { get; set; } // Index: X + 0x98, size: 4

        public short TitleVersion { get; set; } // Index: X + 0x9C, size: 2

        public short ContentCount { get; set; } // Index: X + 0x9E, size: 2

        public short BootContent { get; set; } // Index: X + 0xA0, size: 2

        public short Padding { get; set; } // Index: X + 0xA2, size: 2

        /// <summary>
        /// SHA-256 Hash of the Content Info Records
        /// </summary>
        public byte[] ContentInfoRecordsHash { get; set; } = default!; // Index: X + 0xA4, size: 0x20

        public ContentInfo[] ContentInfoRecords { get; set; } = default!; // index: X + 0xC4, Size: 0x24 * 64

        public ContentChunk[] ContentChunkRecords { get; set; } = default!; // index: 0x9C4, size: 0x30 * ContentCount

        public class ContentInfo
        {
            public short ContentIndexOffset { get; set; } // Index 0, size 2

            public short ContentCommandCount { get; set; } // Index 2, size 2

            /// <summary>
            /// SHA-256 hash of the next k content records that have not been hashed yet 
            /// </summary>
            public byte[] NextRecordsHash { get; set; } = default!; // Index 4, size 0x20
        }

        public class ContentChunk
        {
            public int ContentId { get; set; } // Index 0, size 4

            /// <summary>
            /// Indicates the content type
            /// </summary>
            /// <remarks>
            /// Index	Content Type
            /// 0000	Main Content(.CXI for 3DS executable content/.CFA for 3DS Data Archives/.SRL for TWL content)
            /// 0001	Home Menu Manual(.CFA)
            /// 0002	DLP Child Container(.CFA)
            /// </remarks>
            public short ContentIndex { get; set; } // Index 4, size 2

            /// <summary>
            /// 
            /// </summary>
            /// <remarks>
            /// Flags	Description
            /// 1	Encrypted
            /// 2	Disc
            /// 4	CFM(abbreviation for?)
            /// 0x4000	Optional
            /// 0x8000	Shared
            /// </remarks>
            public short ContentType { get; set; } // Index 6, size 2

            public long ContentSize { get; set; } // Index 8, size 8

            public byte[] Hash { get; set; } = default!; // Index 0x10, size 0x20
        }

        public int GetSerializedSize()
        {
            var (signatureLength, signaturePadding) = GetSignatureFormat(SignatureType);
            var afterSignatureOffset = 4 + signatureLength + signaturePadding;
            var chunkCount = ContentChunkRecords?.Length ?? 0;
            return afterSignatureOffset + 0x9C4 + (chunkCount * 0x30);
        }

        public byte[] ToByteArray()
        {
            var (signatureLength, signaturePadding) = GetSignatureFormat(SignatureType);
            var afterSignatureOffset = 4 + signatureLength + signaturePadding;
            var chunks = ContentChunkRecords ?? Array.Empty<ContentChunk>();
            ContentCount = (short)chunks.Length;

            var chunksBuffer = new byte[chunks.Length * 0x30];
            for (int i = 0; i < chunks.Length; i++)
            {
                var chunk = chunks[i];
                var chunkOffset = i * 0x30;
                WriteInt32BigEndian(chunksBuffer, chunkOffset + 0x00, chunk.ContentId);
                WriteInt16BigEndian(chunksBuffer, chunkOffset + 0x04, chunk.ContentIndex);
                WriteInt16BigEndian(chunksBuffer, chunkOffset + 0x06, chunk.ContentType);
                WriteInt64BigEndian(chunksBuffer, chunkOffset + 0x08, chunk.ContentSize);
                if (chunk.Hash != null)
                {
                    Array.Copy(chunk.Hash, 0, chunksBuffer, chunkOffset + 0x10, Math.Min(chunk.Hash.Length, 0x20));
                }
            }

            using var sha256 = SHA256.Create();
            var chunksHash = sha256.ComputeHash(chunksBuffer);

            if (ContentInfoRecords == null || ContentInfoRecords.Length != 64)
            {
                ContentInfoRecords = new ContentInfo[64];
            }
            for (int i = 0; i < 64; i++)
            {
                if (i == 0)
                {
                    ContentInfoRecords[0] = new ContentInfo
                    {
                        ContentIndexOffset = 0,
                        ContentCommandCount = ContentCount,
                        NextRecordsHash = chunksHash
                    };
                }
                else
                {
                    ContentInfoRecords[i] = new ContentInfo
                    {
                        ContentIndexOffset = 0,
                        ContentCommandCount = 0,
                        NextRecordsHash = new byte[0x20]
                    };
                }
            }

            var contentInfoBuffer = new byte[64 * 0x24];
            for (int i = 0; i < 64; i++)
            {
                var info = ContentInfoRecords[i];
                var infoOffset = i * 0x24;
                WriteInt16BigEndian(contentInfoBuffer, infoOffset + 0, info.ContentIndexOffset);
                WriteInt16BigEndian(contentInfoBuffer, infoOffset + 2, info.ContentCommandCount);
                if (info.NextRecordsHash != null)
                {
                    Array.Copy(info.NextRecordsHash, 0, contentInfoBuffer, infoOffset + 4, Math.Min(info.NextRecordsHash.Length, 0x20));
                }
            }

            ContentInfoRecordsHash = sha256.ComputeHash(contentInfoBuffer);

            var buffer = new byte[afterSignatureOffset + 0x9C4 + chunksBuffer.Length];
            WriteInt32BigEndian(buffer, 0, SignatureType);
            if (Signature != null)
            {
                Array.Copy(Signature, 0, buffer, 4, Math.Min(Signature.Length, signatureLength));
            }

            if (SignatureIssuer != null)
            {
                Array.Copy(SignatureIssuer, 0, buffer, afterSignatureOffset + 0x00, Math.Min(SignatureIssuer.Length, 0x40));
            }
            buffer[afterSignatureOffset + 0x40] = Version;
            buffer[afterSignatureOffset + 0x41] = CaCrlVersion;
            buffer[afterSignatureOffset + 0x42] = SignerCrlVersion;
            buffer[afterSignatureOffset + 0x43] = Reserved1;
            WriteInt64BigEndian(buffer, afterSignatureOffset + 0x44, SystemVersion);
            WriteInt64BigEndian(buffer, afterSignatureOffset + 0x4C, TitleId);
            WriteInt32BigEndian(buffer, afterSignatureOffset + 0x54, TitleType);
            WriteInt16BigEndian(buffer, afterSignatureOffset + 0x58, GroupId);
            WriteInt32BigEndian(buffer, afterSignatureOffset + 0x5A, SaveDataSize);
            WriteInt32BigEndian(buffer, afterSignatureOffset + 0x5E, SrlPrivateSaveDataSize);
            WriteInt32BigEndian(buffer, afterSignatureOffset + 0x62, Reserved2);
            buffer[afterSignatureOffset + 0x66] = SrlFlag;
            if (Reserved3 != null)
            {
                Array.Copy(Reserved3, 0, buffer, afterSignatureOffset + 0x67, Math.Min(Reserved3.Length, 0x31));
            }
            WriteInt32BigEndian(buffer, afterSignatureOffset + 0x98, AccessRights);
            WriteInt16BigEndian(buffer, afterSignatureOffset + 0x9C, TitleVersion);
            WriteInt16BigEndian(buffer, afterSignatureOffset + 0x9E, ContentCount);
            WriteInt16BigEndian(buffer, afterSignatureOffset + 0xA0, BootContent);
            WriteInt16BigEndian(buffer, afterSignatureOffset + 0xA2, Padding);
            Array.Copy(ContentInfoRecordsHash, 0, buffer, afterSignatureOffset + 0xA4, 0x20);
            Array.Copy(contentInfoBuffer, 0, buffer, afterSignatureOffset + 0xC4, contentInfoBuffer.Length);
            Array.Copy(chunksBuffer, 0, buffer, afterSignatureOffset + 0x9C4, chunksBuffer.Length);

            return buffer;
        }

        private static void WriteInt16BigEndian(byte[] buffer, int offset, short value)
        {
            buffer[offset] = (byte)(value >> 8);
            buffer[offset + 1] = (byte)value;
        }

        private static void WriteInt32BigEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static void WriteInt64BigEndian(byte[] buffer, int offset, long value)
        {
            buffer[offset] = (byte)(value >> 56);
            buffer[offset + 1] = (byte)(value >> 48);
            buffer[offset + 2] = (byte)(value >> 40);
            buffer[offset + 3] = (byte)(value >> 32);
            buffer[offset + 4] = (byte)(value >> 24);
            buffer[offset + 5] = (byte)(value >> 16);
            buffer[offset + 6] = (byte)(value >> 8);
            buffer[offset + 7] = (byte)value;
        }
    }
}
