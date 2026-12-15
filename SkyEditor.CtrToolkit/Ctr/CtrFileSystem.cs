using SkyEditor.CtrToolkit.Infrastructure;
using SkyEditor.IO;
using SkyEditor.IO.Binary;
using SkyEditor.IO.FileSystem;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SkyEditor.CtrToolkit.Ctr
{
    public class CtrFileSystem : IFileSystem, IDisposable
    {
        public CtrFileSystem(ThreeDsRom rom, string virtualPath, IFileSystem virtualFileSystem, bool disposeVirtualPath)
        {
            this.rom = rom ?? throw new ArgumentNullException(nameof(rom));
            this.virtualPath = virtualPath ?? throw new ArgumentNullException(nameof(virtualPath));
            this.virtualFileSystem = virtualFileSystem ?? throw new ArgumentNullException(nameof(virtualFileSystem));
            this.disposeVirtualPath = disposeVirtualPath;
        }

        protected readonly ThreeDsRom rom;

        /// <summary>
        /// The I/O provider used for the virtual file system (aka the staging area used to store changes that have not been saved)
        /// </summary>
        protected readonly IFileSystem? virtualFileSystem;

        /// <summary>
        /// Path in the current I/O provider where temporary files are stored
        /// </summary>
        protected readonly string virtualPath;

        /// <summary>
        /// Whether or not to delete <see cref="virtualPath"/> on dispose
        /// </summary>
        protected readonly bool disposeVirtualPath;

        /// <summary>
        /// Keeps track of files that have been logically deleted
        /// </summary>
        protected List<string> BlacklistedPaths { get; } = new List<string>();

        public string WorkingDirectory
        {
            get
            {
                var path = new StringBuilder();
                foreach (var item in _workingDirectoryParts)
                {
                    if (!string.IsNullOrEmpty(item))
                    {
                        path.Append("/");
                        path.Append(item);
                    }
                }
                path.Append("/");
                return path.ToString();
            }
            set
            {
                _workingDirectoryParts = GetPathParts(value);
            }
        }

        private string[] _workingDirectoryParts = Array.Empty<string>();

        protected string[] GetPathParts(string path)
        {
            var parts = new List<string>();

            path = path.Replace('\\', '/');
            if (!path.StartsWith("/") && !(_workingDirectoryParts.Length == 1 && _workingDirectoryParts[0] == string.Empty))
            {
                parts.AddRange(_workingDirectoryParts);
            }

            foreach (var item in path.TrimStart('/').Split('/'))
            {
                switch (item)
                {
                    case "":
                    case ".":
                        break;
                    case "..":
                        if (parts.Count > 0)
                        {
                            parts.RemoveAt(parts.Count - 1);
                        }
                        break;
                    default:
                        parts.Add(item);
                        break;
                }
            }
            if (parts.Count == 0)
            {
                parts.Add(string.Empty);
            }
            return parts.ToArray();
        }

        public void ResetWorkingDirectory()
        {
            WorkingDirectory = "/";
        }

        private string FixPath(string path)
        {
            var fixedPath = path.Replace('\\', '/');

            if (fixedPath.StartsWith("/"))
            {
                return fixedPath;
            }
            else
            {
                return Path.Combine(WorkingDirectory, path).Replace('\\', '/');
            }
        }

        private string GetVirtualPath(string path)
        {
            return Path.Combine(virtualPath, path.TrimStart('/'));
        }

        private IReadOnlyBinaryDataAccessor? GetDataReference(string[] parts, bool throwIfNotFound = true)
        {
            if (rom.Container == null)
            {
                if (throwIfNotFound)
                {
                    var path = "/" + string.Join("/", parts);
                    throw new FileNotFoundException(string.Format(Properties.Resources.ThreeDsRom_ErrorRomFileNotFound, path), path);
                }
                return null;
            }

            IReadOnlyBinaryDataAccessor? getExeFsDataReference(string[] pathParts, int partitionId)
            {
                if (pathParts.Length == 2)
                {
                    var data = rom.GetPartitionOrDefault(partitionId)?.ExeFs?.Files[pathParts.Last()]?.RawData;
                    if (data == null)
                    {
                        return null;
                    }
                    return new BinaryFile(data);
                }

                return null;
            }

            IReadOnlyBinaryDataAccessor? getRomFsDataReference(string[] pathParts, int partitionId)
            {
                var romFs = rom.GetPartitionOrDefault(partitionId)?.RomFs;
                var currentDirectory = romFs?.Level3.RootDirectoryMetadataTable;
                for (int i = 1; i < pathParts.Length - 1; i += 1)
                {
                    currentDirectory = currentDirectory?.ChildDirectories.FirstOrDefault(x => string.Compare(x.Name, pathParts[i], true) == 0);
                }
                if (currentDirectory != null)
                {
                    var table = romFs?.Level3?.RootDirectoryMetadataTable;
                    if (table == null)
                    {
                        return null;
                    }

                    if (ReferenceEquals(currentDirectory, table))
                    {
                        // The root RomFS directory doesn't contain files; those are located in the level 3
                        return romFs?.Level3?.RootFiles?.FirstOrDefault(f => string.Compare(f.Name, pathParts.Last(), true) == 0)?.GetDataReference();
                    }
                    else
                    {
                        return currentDirectory.ChildFiles.FirstOrDefault(f => string.Compare(f.Name, pathParts.Last(), true) == 0)?.GetDataReference();
                    }
                }

                return null;
            }

            IReadOnlyBinaryDataAccessor? dataReference = null;

            var firstDirectory = parts[0].ToLower();
            switch (firstDirectory)
            {
                case "ncsdheader.bin":
                    if (rom.Container is NcsdFile ncsd)
                    {
                        dataReference = new BinaryFile(ncsd.Header.ToByteArray());
                    }
                    break;
                case "exefs-0":
                case "exefs":
                    dataReference = getExeFsDataReference(parts, 0);
                    break;
                case "romfs-0":
                case "romfs":
                    dataReference = getRomFsDataReference(parts, 0);
                    break;
                case "romfs-1":
                case "manual":
                    dataReference = getRomFsDataReference(parts, 1);
                    break;
                case "romfs-2":
                case "downloadplay":
                    dataReference = getRomFsDataReference(parts, 2);
                    break;
                case "romfs-6":
                case "n3dsupdate":
                    dataReference = getRomFsDataReference(parts, 6);
                    break;
                case "romfs-7":
                case "o3dsupdate":
                    dataReference = getRomFsDataReference(parts, 7);
                    break;
                case "header.bin":
                    dataReference = rom.GetPartitionOrDefault(0)?.Header?.ToBinary();
                    break;
                case "exheader.bin":
                    var exHeader0 = rom.GetPartitionOrDefault(0)?.ExHeader;
                    dataReference = exHeader0 != null ? new BinaryFile(exHeader0.ToByteArray()) : null;
                    break;
                case "plainregion.txt":
                    var plain0 = rom.GetPartitionOrDefault(0)?.PlainRegion;
                    dataReference = plain0 != null ? new BinaryFile(Encoding.ASCII.GetBytes(plain0)) : null;
                    break;
                case "logo.bin":
                    var logo0 = rom.GetPartitionOrDefault(0)?.Logo;
                    dataReference = logo0 != null ? new BinaryFile(logo0) : null;
                    break;
                default:
                    if (firstDirectory.StartsWith("romfs-"))
                    {
                        var partitionNumRaw = firstDirectory.Split("-".ToCharArray(), 2)[1];
                        if (int.TryParse(partitionNumRaw, out var partitionNum))
                        {
                            dataReference = getRomFsDataReference(parts, partitionNum);
                        }
                    }
                    else if (firstDirectory.StartsWith("exefs-"))
                    {
                        var partitionNumRaw = firstDirectory.Split("-".ToCharArray(), 2)[1];
                        if (int.TryParse(partitionNumRaw, out var partitionNum))
                        {
                            dataReference = getExeFsDataReference(parts, partitionNum);
                        }
                    }
                    else if (firstDirectory.StartsWith("header-"))
                    {
                        var partitionNumRaw = firstDirectory.Split("-".ToCharArray(), 2)[1].Split(".".ToCharArray(), 2)[0];
                        if (int.TryParse(partitionNumRaw, out var partitionNum))
                        {
                            dataReference = rom.GetPartitionOrDefault(partitionNum)?.Header?.ToBinary();
                        }
                    }
                    else if (firstDirectory.StartsWith("exheader-"))
                    {
                        var partitionNumRaw = firstDirectory.Split("-".ToCharArray(), 2)[1].Split(".".ToCharArray(), 2)[0];
                        if (int.TryParse(partitionNumRaw, out var partitionNum))
                        {
                            var exHeader = rom.GetPartitionOrDefault(partitionNum)?.ExHeader;
                            dataReference = exHeader != null ? new BinaryFile(exHeader.ToByteArray()) : null;
                        }
                    }
                    else if (firstDirectory.StartsWith("plainregion-"))
                    {
                        var partitionNumRaw = firstDirectory.Split("-".ToCharArray(), 2)[1].Split(".".ToCharArray(), 2)[0];
                        if (int.TryParse(partitionNumRaw, out var partitionNum))
                        {
                            var plain = rom.GetPartitionOrDefault(partitionNum)?.PlainRegion;
                            dataReference = plain != null ? new BinaryFile(Encoding.ASCII.GetBytes(plain)) : null;
                        }
                    }
                    else if (firstDirectory.StartsWith("logo-"))
                    {
                        var partitionNumRaw = firstDirectory.Split("-".ToCharArray(), 2)[1].Split(".".ToCharArray(), 2)[0];
                        if (int.TryParse(partitionNumRaw, out var partitionNum))
                        {
                            var logo = rom.GetPartitionOrDefault(partitionNum)?.Logo;
                            dataReference = logo != null ? new BinaryFile(logo) : null;
                        }
                    }
                    break;
            }

            if (dataReference != null)
            {
                return dataReference;
            }

            if (throwIfNotFound)
            {
                var path = "/" + string.Join("/", parts);
                throw new FileNotFoundException(string.Format(Properties.Resources.ThreeDsRom_ErrorRomFileNotFound, path), path);
            }
            else
            {
                return null;
            }
        }

        public long GetFileLength(string filename)
        {
            var fixedPath = FixPath(filename);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                throw new FileNotFoundException(string.Format(Properties.Resources.ThreeDsRom_ErrorRomFileNotFound, filename), filename);
            }

            var vPath = GetVirtualPath(fixedPath);
            if (virtualFileSystem != null && virtualFileSystem.FileExists(vPath))
            {
                return virtualFileSystem.GetFileLength(vPath);
            }

            var file = GetDataReference(GetPathParts(fixedPath));
            if (file == null)
            {
                throw new FileNotFoundException(string.Format(Properties.Resources.ThreeDsRom_ErrorRomFileNotFound, filename), filename);
            }
            return file.Length;
        }

        public bool FileExists(string filename)
        {
            var fixedPath = FixPath(filename);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                return false;
            }

            var vPath = GetVirtualPath(fixedPath);
            return (virtualFileSystem != null && virtualFileSystem.FileExists(vPath))
                || GetDataReference(GetPathParts(fixedPath), false) != null;
        }

        private bool DirectoryExists(string[] parts)
        {
            if (rom.Container == null)
            {
                return false;
            }

            bool romfsDirectoryExists(string[] pathParts, int partitionId)
            {
                var currentDirectory = rom.GetPartitionOrDefault(partitionId)?.RomFs?.Level3.RootDirectoryMetadataTable;
                for (int i = 1; i < pathParts.Length; i += 1)
                {
                    currentDirectory = currentDirectory?.ChildDirectories.FirstOrDefault(x => string.Compare(x.Name, pathParts[i], true) == 0);
                }
                return currentDirectory != null;
            }

            if (parts.Length == 1)
            {
                var dirName = parts[0].ToLower();
                switch (dirName)
                {
                    case "":
                        return true;
                    case "exefs-0":
                    case "exefs":
                        return rom.GetPartitionOrDefault(0)?.ExeFs != null;
                    case "romfs-0":
                    case "romfs":
                        return rom.GetPartitionOrDefault(0)?.RomFs != null;
                    case "romfs-1":
                    case "manual":
                        return rom.GetPartitionOrDefault(1)?.RomFs != null;
                    case "romfs-2":
                    case "downloadplay":
                        return rom.GetPartitionOrDefault(2)?.RomFs != null;
                    case "romfs-6":
                    case "n3dsupdate":
                        return rom.GetPartitionOrDefault(6)?.RomFs != null;
                    case "romfs-7":
                    case "o3dsupdate":
                        return rom.GetPartitionOrDefault(7)?.RomFs != null;
                    default:
                        if (dirName.StartsWith("romfs-"))
                        {
                            var partitionNumRaw = dirName.Split("-".ToCharArray(), 2)[1];
                            if (int.TryParse(partitionNumRaw, out var partitionNum))
                            {
                                return rom.GetPartitionOrDefault(partitionNum)?.RomFs != null;
                            }
                        }
                        else if (dirName.StartsWith("exefs-"))
                        {
                            var partitionNumRaw = dirName.Split("-".ToCharArray(), 2)[1];
                            if (int.TryParse(partitionNumRaw, out var partitionNum))
                            {
                                return rom.GetPartitionOrDefault(partitionNum)?.ExeFs != null;
                            }
                        }
                        return false;
                }
            }
            else if (parts.Length == 0)
            {
                throw new ArgumentException("Argument cannot be empty", nameof(parts));
            }
            else
            {
                var dirName = parts[0].ToLower();
                switch (dirName)
                {
                    case "exefs-0":
                    case "exefs":
                        // Directories inside exefs are not supported
                        return false;
                    case "romfs-0":
                    case "romfs":
                        return romfsDirectoryExists(parts, 0);
                    case "romfs-1":
                    case "manual":
                        return romfsDirectoryExists(parts, 1);
                    case "romfs-2":
                    case "downloadplay":
                        return romfsDirectoryExists(parts, 2);
                    case "romfs-6":
                    case "n3dsupdate":
                        return romfsDirectoryExists(parts, 6);
                    case "romfs-7":
                    case "o3dsupdate":
                        return romfsDirectoryExists(parts, 7);
                    default:
                        if (dirName.StartsWith("romfs-"))
                        {
                            var partitionNumRaw = dirName.Split("-".ToCharArray(), 2)[1];
                            if (int.TryParse(partitionNumRaw, out var partitionNum))
                            {
                                return romfsDirectoryExists(parts, partitionNum);
                            }
                        }
                        else if (dirName.StartsWith("exefs-"))
                        {
                            // Directories inside exefs are not supported
                            return false;
                        }
                        return false;
                }
            }
        }

        public bool DirectoryExists(string path)
        {
            var fixedPath = FixPath(path);
            return !BlacklistedPaths.Contains(fixedPath)
                && ((virtualFileSystem != null && virtualFileSystem.DirectoryExists(GetVirtualPath(fixedPath)))
                    || DirectoryExists(GetPathParts(fixedPath)));
        }

        public void CreateDirectory(string path)
        {
            var fixedPath = FixPath(path);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                BlacklistedPaths.Remove(fixedPath);
            }

            if (!DirectoryExists(fixedPath))
            {
                virtualFileSystem?.CreateDirectory(GetVirtualPath(fixedPath));
            }
        }

        public string[] GetFiles(string path, string searchPattern, bool topDirectoryOnly)
        {
            var searchPatternRegex = new Regex(GetFileSearchRegex(searchPattern), RegexOptions.Compiled | RegexOptions.IgnoreCase);
            var parts = GetPathParts(path);
            var output = new List<string>();

            void addRomFsFiles(int partitionId)
            {
                var directory = "/" + rom.GetRomFsDirectoryName(partitionId) + "/";
                var romFs = rom.GetPartitionOrDefault(partitionId)?.RomFs;
                var currentDirectory = romFs?.Level3.RootDirectoryMetadataTable;
                for (int i = 1; i < parts.Length; i += 1)
                {
                    currentDirectory = currentDirectory?.ChildDirectories.FirstOrDefault(x => string.Compare(x.Name, parts[i], true) == 0);
                    if (currentDirectory == null)
                    {
                        break;
                    }
                    directory += currentDirectory.Name + "/";
                }

                if (currentDirectory != null && romFs != null)
                {
                    IEnumerable<string> files;
                    if (ReferenceEquals(currentDirectory, romFs.Level3.RootDirectoryMetadataTable))
                    {
                        // The root RomFS directory doesn't contain files; those are located in the level 3
                        files = romFs.Level3.RootFiles
                            .Where(f => searchPatternRegex.IsMatch(f.Name))
                            .Select(f => directory + f.Name);
                    }
                    else
                    {
                        files = currentDirectory.ChildFiles
                            .Where(f => searchPatternRegex.IsMatch(f.Name))
                            .Select(f => directory + f.Name);
                    }

                    foreach (var file in files)
                    {
                        if (!BlacklistedPaths.Contains(file))
                        {
                            output.Add(file);
                        }
                    }

                    if (!topDirectoryOnly)
                    {
                        foreach (var d in currentDirectory.ChildDirectories)
                        {
                            output.AddRange(GetFiles(directory + d.Name + "/", searchPattern, topDirectoryOnly));
                        }
                    }
                }
            }

            if (rom.Container != null)
            {
                var dirName = parts[0].ToLower();
                switch (dirName)
                {
                    case "" when parts.Length == 1:
                        if (rom.Container is NcsdFile && searchPatternRegex.IsMatch("NcsdHeader.bin"))
                        {
                            var ncsdHeaderPath = "/NcsdHeader.bin";
                            if (!BlacklistedPaths.Contains(ncsdHeaderPath))
                            {
                                output.Add(ncsdHeaderPath);
                            }
                        }

                        for (int i = 0; i < rom.Partitions.Length; i++)
                        {
                            var partition = rom.Partitions[i];
                            if (partition == null)
                            {
                                continue;
                            }

                            if (partition.Header != null)
                            {
                                var headerName = ThreeDsRom.GetHeaderFileName(i);
                                if (searchPatternRegex.IsMatch(headerName) && !BlacklistedPaths.Contains("/" + headerName))
                                {
                                    output.Add("/" + headerName);
                                }
                            }
                            if (partition.ExHeader != null)
                            {
                                var exheaderName = ThreeDsRom.GetExHeaderFileName(i);
                                if (searchPatternRegex.IsMatch(exheaderName) && !BlacklistedPaths.Contains("/" + exheaderName))
                                {
                                    output.Add("/" + exheaderName);
                                }
                            }
                            if (partition.PlainRegion != null)
                            {
                                var plainRegionName = ThreeDsRom.GetPlainRegionFileName(i);
                                if (searchPatternRegex.IsMatch(plainRegionName) && !BlacklistedPaths.Contains("/" + plainRegionName))
                                {
                                    output.Add("/" + plainRegionName);
                                }
                            }
                            if (partition.Logo != null)
                            {
                                var logoName = ThreeDsRom.GetLogoFileName(i);
                                if (searchPatternRegex.IsMatch(logoName) && !BlacklistedPaths.Contains("/" + logoName))
                                {
                                    output.Add("/" + logoName);
                                }
                            }

                            if (!topDirectoryOnly)
                            {
                                if (partition.ExeFs != null)
                                {
                                    output.AddRange(GetFiles("/" + ThreeDsRom.GetExeFsDirectoryName(i), searchPattern, topDirectoryOnly));
                                }
                                if (partition.RomFs != null)
                                {
                                    output.AddRange(GetFiles("/" + rom.GetRomFsDirectoryName(i), searchPattern, topDirectoryOnly));
                                }
                            }
                        }
                        break;
                    case "exefs" when parts.Length == 1:
                    case "exefs-0" when parts.Length == 1:
                        var exefs0 = rom.GetPartitionOrDefault(0)?.ExeFs;
                        if (exefs0 != null)
                        {
                            foreach (var file in exefs0.Files.Keys.Where(f => searchPatternRegex.IsMatch(f) && !string.IsNullOrWhiteSpace(f)))
                            {
                                var filePath = "/ExeFS/" + file;
                                if (!BlacklistedPaths.Contains(filePath))
                                {
                                    output.Add(filePath);
                                }
                            }
                        }
                        break;
                    case "romfs":
                    case "romfs-0":
                        addRomFsFiles(0);
                        break;
                    case "manual":
                    case "romfs-1":
                        addRomFsFiles(1);
                        break;
                    case "downloadplay":
                    case "romfs-2":
                        addRomFsFiles(2);
                        break;
                    case "n3dsupdate":
                    case "romfs-6":
                        addRomFsFiles(6);
                        break;
                    case "o3dsupdate":
                    case "romfs-7":
                        addRomFsFiles(7);
                        break;
                    default:
                        if (dirName.StartsWith("romfs-"))
                        {
                            var partitionNumRaw = dirName.Split("-".ToCharArray(), 2)[1];
                            if (int.TryParse(partitionNumRaw, out var partitionNum))
                            {
                                addRomFsFiles(partitionNum);
                            }
                        }
                        else if (dirName.StartsWith("exefs-"))
                        {
                            var partitionNumRaw = dirName.Split("-".ToCharArray(), 2)[1];
                            if (int.TryParse(partitionNumRaw, out var partitionNum))
                            {
                                var exefs = rom.GetPartitionOrDefault(partitionNum)?.ExeFs;
                                if (exefs != null)
                                {
                                    foreach (var file in exefs.Files.Keys.Where(f => searchPatternRegex.IsMatch(f) && !string.IsNullOrWhiteSpace(f)))
                                    {
                                        var filePath = "/" + ThreeDsRom.GetExeFsDirectoryName(partitionNum) + "/" + file;
                                        if (!BlacklistedPaths.Contains(filePath))
                                        {
                                            output.Add(filePath);
                                        }
                                    }
                                }
                            }
                        }
                        break;
                }
            }

            // Apply shadowed files
            var vPath = GetVirtualPath(path);
            if (virtualFileSystem != null && virtualFileSystem.DirectoryExists(vPath))
            {
                foreach (var item in virtualFileSystem.GetFiles(vPath, searchPattern, topDirectoryOnly))
                {
                    var overlayPath = "/" + PathUtilities.MakeRelativePath(item, virtualPath).TrimStart('/');
                    if (!BlacklistedPaths.Contains(overlayPath) && !output.Contains(overlayPath, StringComparer.OrdinalIgnoreCase))
                    {
                        output.Add(overlayPath);
                    }
                }
            }

            return output.ToArray();
        }

        public string[] GetDirectories(string path, bool topDirectoryOnly)
        {
            var parts = GetPathParts(path);
            var output = new List<string>();

            void addRomFsDirectories(int partitionId)
            {
                var directory = "/" + rom.GetRomFsDirectoryName(partitionId) + "/";
                var currentDirectory = rom.GetPartitionOrDefault(partitionId)?.RomFs?.Level3.RootDirectoryMetadataTable;
                for (int i = 1; i < parts.Length; i += 1)
                {
                    currentDirectory = currentDirectory?.ChildDirectories.FirstOrDefault(x => string.Compare(x.Name, parts[i], true) == 0);
                    if (currentDirectory == null)
                    {
                        break;
                    }
                    directory += currentDirectory.Name + "/";
                }
                if (currentDirectory != null)
                {
                    var dirs = currentDirectory.ChildDirectories
                        .Select(f => directory + f.Name + "/")
                        .Where(d => !BlacklistedPaths.Contains(d));
                    output.AddRange(dirs);

                    if (!topDirectoryOnly)
                    {
                        foreach (var d in currentDirectory.ChildDirectories)
                        {
                            output.AddRange(GetDirectories(directory + d.Name + "/", topDirectoryOnly));
                        }
                    }
                }
            }

            if (rom.Container != null)
            {
                var dirName = parts[0].ToLower();
                switch (dirName)
                {
                    case "" when parts.Length == 1:
                        for (int i = 0; i < rom.Partitions.Length; i++)
                        {
                            var partition = rom.Partitions[i];
                            if (partition == null)
                            {
                                continue;
                            }

                            if (partition.ExeFs != null)
                            {
                                var exeFsDir = "/" + ThreeDsRom.GetExeFsDirectoryName(i) + "/";
                                if (!BlacklistedPaths.Contains(exeFsDir))
                                {
                                    output.Add(exeFsDir);
                                }
                                if (!topDirectoryOnly)
                                {
                                    output.AddRange(GetDirectories("/" + ThreeDsRom.GetExeFsDirectoryName(i), topDirectoryOnly));
                                }
                            }
                            if (partition.RomFs != null)
                            {
                                var romFsDir = "/" + rom.GetRomFsDirectoryName(i) + "/";
                                if (!BlacklistedPaths.Contains(romFsDir))
                                {
                                    output.Add(romFsDir);
                                }
                                if (!topDirectoryOnly)
                                {
                                    output.AddRange(GetDirectories("/" + rom.GetRomFsDirectoryName(i), topDirectoryOnly));
                                }
                            }
                        }
                        break;
                    case "exefs" when parts.Length == 1:
                        // ExeFs doesn't support directories
                        break;
                    case "romfs":
                    case "romfs-0":
                        addRomFsDirectories(0);
                        break;
                    case "manual":
                    case "romfs-1":
                        addRomFsDirectories(1);
                        break;
                    case "downloadplay":
                    case "romfs-2":
                        addRomFsDirectories(2);
                        break;
                    case "n3dsupdate":
                    case "romfs-6":
                        addRomFsDirectories(6);
                        break;
                    case "o3dsupdate":
                    case "romfs-7":
                        addRomFsDirectories(7);
                        break;
                    default:
                        if (dirName.StartsWith("romfs-"))
                        {
                            var partitionNumRaw = dirName.Split("-".ToCharArray(), 2)[1];
                            if (int.TryParse(partitionNumRaw, out var partitionNum))
                            {
                                addRomFsDirectories(partitionNum);
                            }
                        }
                        break;
                }
            }

            // Apply shadowed directories
            var vPath = GetVirtualPath(path);
            if (virtualFileSystem != null && virtualFileSystem.DirectoryExists(vPath))
            {
                foreach (var item in virtualFileSystem.GetDirectories(vPath, topDirectoryOnly))
                {
                    var overlayPath = "/" + PathUtilities.MakeRelativePath(item, virtualPath).TrimStart('/');
                    if (!BlacklistedPaths.Contains(overlayPath) && !output.Contains(overlayPath, StringComparer.OrdinalIgnoreCase))
                    {
                        output.Add(overlayPath);
                    }
                }
            }

            return output.ToArray();
        }

        public byte[] ReadAllBytes(string filename)
        {
            var fixedPath = FixPath(filename);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                throw new FileNotFoundException(string.Format(Properties.Resources.ThreeDsRom_ErrorRomFileNotFound, filename), filename);
            }

            var vPath = GetVirtualPath(fixedPath);
            if (virtualFileSystem != null && virtualFileSystem.FileExists(vPath))
            {
                return virtualFileSystem.ReadAllBytes(vPath);
            }
            else
            {
                var data = GetDataReference(GetPathParts(fixedPath));
                if (data == null)
                {
                    throw new FileNotFoundException(string.Format(Properties.Resources.ThreeDsRom_ErrorRomFileNotFound, filename), filename);
                }
                return data.ReadArray();
            }
        }

        public IReadOnlyBinaryDataAccessor? GetFileReference(string filename)
        {
            var fixedPath = FixPath(filename);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                throw new FileNotFoundException(string.Format(Properties.Resources.ThreeDsRom_ErrorRomFileNotFound, filename), filename);
            }

            var vPath = GetVirtualPath(fixedPath);
            if (virtualFileSystem != null && virtualFileSystem.FileExists(vPath))
            {
                return new BinaryFile(virtualFileSystem.ReadAllBytes(vPath));
            }
            else
            {
                return GetDataReference(GetPathParts(fixedPath));
            }
        }

        public void CopyFile(string sourceFilename, string destinationFilename)
        {
            this.WriteAllBytes(destinationFilename, ReadAllBytes(sourceFilename));
        }

        public void DeleteFile(string filename)
        {
            var fixedPath = FixPath(filename);
            if (!BlacklistedPaths.Contains(fixedPath))
            {
                BlacklistedPaths.Add(fixedPath);
            }

            var vPath = GetVirtualPath(fixedPath);
            if (virtualFileSystem != null && virtualFileSystem.FileExists(vPath))
            {
                virtualFileSystem.DeleteFile(vPath);
            }
        }

        public void DeleteDirectory(string path)
        {
            var fixedPath = FixPath(path);
            if (!BlacklistedPaths.Contains(fixedPath))
            {
                BlacklistedPaths.Add(fixedPath);
            }

            var vPath = GetVirtualPath(fixedPath);
            if (virtualFileSystem != null && virtualFileSystem.DirectoryExists(vPath))
            {
                virtualFileSystem.DeleteDirectory(vPath);
            }
        }

        public string GetTempFilename()
        {
            var path = "/temp/files/" + Guid.NewGuid().ToString();
            this.WriteAllBytes(path, Array.Empty<byte>());
            return path;
        }

        public string GetTempDirectory()
        {
            var path = "/temp/dirs/" + Guid.NewGuid().ToString();
            CreateDirectory(path);
            return path;
        }

        public Stream OpenFile(string filename)
        {
            if (virtualFileSystem == null)
            {
                throw new NotSupportedException("Cannot open a file as a stream without an IO provider.");
            }

            var fixedPath = FixPath(filename);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                BlacklistedPaths.Remove(fixedPath);
            }

            var vPath = GetVirtualPath(fixedPath);
            var virtualDirectory = Path.GetDirectoryName(vPath);
            if (string.IsNullOrEmpty(virtualDirectory))
            {
                throw new InvalidOperationException($"Could not get directory for virtual path '{vPath}'");
            }
            if (!virtualFileSystem.DirectoryExists(virtualDirectory))
            {
                virtualFileSystem.CreateDirectory(virtualDirectory);
            }

            var alreadyExistsInVirtual = virtualFileSystem.FileExists(vPath);
            var file = virtualFileSystem.OpenFile(vPath);
            if (!alreadyExistsInVirtual)
            {
                var entry = GetDataReference(GetPathParts(fixedPath), false);
                if (entry != null)
                {
                    var data = entry.ReadArray();
                    file.Write(data, 0, data.Length);
                    file.Position = 0;
                }
            }

            return file;
        }

        public Stream OpenFileReadOnly(string filename)
        {
            var fixedPath = FixPath(filename);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                throw new FileNotFoundException(string.Format(Properties.Resources.ThreeDsRom_ErrorRomFileNotFound, filename), filename);
            }

            if (virtualFileSystem != null)
            {
                var vPath = GetVirtualPath(fixedPath);
                if (virtualFileSystem.FileExists(vPath))
                {
                    return virtualFileSystem.OpenFileReadOnly(vPath);
                }
            }

            return new MemoryStream(ReadAllBytes(fixedPath));
        }

        public Stream OpenFileWriteOnly(string filename)
        {
            if (virtualFileSystem == null)
            {
                throw new NotSupportedException("Cannot open a file as a stream without an IO provider.");
            }

            var fixedPath = FixPath(filename);
            if (BlacklistedPaths.Contains(fixedPath))
            {
                BlacklistedPaths.Remove(fixedPath);
            }

            var vPath = GetVirtualPath(fixedPath);
            var virtualDirectory = Path.GetDirectoryName(vPath);
            if (string.IsNullOrEmpty(virtualDirectory))
            {
                throw new InvalidOperationException($"Could not get directory for virtual path '{vPath}'");
            }
            if (!virtualFileSystem.DirectoryExists(virtualDirectory))
            {
                virtualFileSystem.CreateDirectory(virtualDirectory);
            }

            var alreadyExistsInVirtual = virtualFileSystem.FileExists(vPath);
            var file = virtualFileSystem.OpenFile(vPath);
            if (!alreadyExistsInVirtual)
            {
                var entry = GetDataReference(GetPathParts(fixedPath), false);
                if (entry != null)
                {
                    var data = entry.ReadArray();
                    file.Write(data, 0, data.Length);
                    file.Position = 0;
                }
            }

            return file;
        }

        /// <summary>
        /// Gets a regular expression for the given search pattern for use with <see cref="GetFiles(string, string, bool)"/>.  Do not provide asterisks.
        /// </summary>
        private static StringBuilder GetFileSearchRegexQuestionMarkOnly(string searchPattern)
        {
            var parts = searchPattern.Split('?');
            var regexString = new StringBuilder();
            foreach (var item in parts)
            {
                regexString.Append(Regex.Escape(item));
                if (item != parts[parts.Length - 1])
                {
                    regexString.Append(".?");
                }
            }
            return regexString;
        }

        /// <summary>
        /// Gets a regular expression for the given search pattern for use with <see cref="GetFiles(string, string, bool)"/>.
        /// </summary>
        private static string GetFileSearchRegex(string searchPattern)
        {
            var asteriskParts = searchPattern.Split('*');
            var regexString = new StringBuilder();

            foreach (var part in asteriskParts)
            {
                if (string.IsNullOrEmpty(part))
                {
                    // Asterisk
                    regexString.Append(".*");
                }
                else
                {
                    regexString.Append(GetFileSearchRegexQuestionMarkOnly(part));
                }
            }

            return regexString.ToString();
        }

        public virtual void Dispose()
        {
            if (virtualFileSystem != null && disposeVirtualPath && virtualFileSystem.DirectoryExists(virtualPath))
            {
                virtualFileSystem.DeleteDirectory(virtualPath);
            }
        }
    }
}
