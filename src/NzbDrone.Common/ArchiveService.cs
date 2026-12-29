using System;
using System.Collections.Generic;
using System.IO;
using ICSharpCode.SharpZipLib.Core;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;
using ICSharpCode.SharpZipLib.Zip;
using NLog;
using NzbDrone.Common.Disk;

namespace NzbDrone.Common
{
    public interface IArchiveService
    {
        void Extract(string compressedFile, string destination);
        void CreateZip(string path, IEnumerable<string> files);
    }

    public class ArchiveService : IArchiveService
    {
        private readonly Logger _logger;

        public ArchiveService(Logger logger)
        {
            _logger = logger;
        }

        public void Extract(string compressedFile, string destination)
        {
            _logger.Debug("Extracting archive [{0}] to [{1}]", compressedFile, destination);

            if (compressedFile.EndsWith(".zip", StringComparison.InvariantCultureIgnoreCase))
            {
                ExtractZip(compressedFile, destination);
            }
            else
            {
                ExtractTgz(compressedFile, destination);
            }

            _logger.Debug("Extraction complete.");
        }

        public void CreateZip(string path, IEnumerable<string> files)
        {
            _logger.Debug("Creating archive {0}", path);

            using var zipFile = ZipFile.Create(path);

            zipFile.BeginUpdate();

            foreach (var file in files)
            {
                zipFile.Add(file, Path.GetFileName(file));
            }

            zipFile.CommitUpdate();
        }

        private void ExtractZip(string compressedFile, string destination)
        {
            using (var fileStream = File.OpenRead(compressedFile))
            {
                var zipFile = new ZipFile(fileStream);

                _logger.Debug("Validating Archive {0}", compressedFile);

                if (!zipFile.TestArchive(true, TestStrategy.FindFirstError, OnZipError))
                {
                    throw new IOException(string.Format("File {0} failed archive validation.", compressedFile));
                }

                foreach (ZipEntry zipEntry in zipFile)
                {
                    if (!zipEntry.IsFile)
                    {
                        continue; // Ignore directories
                    }

                    var entryFileName = zipEntry.Name;

                    // Unix symbolic link entries (S_IFLNK) in the external attributes can escape the
                    // destination even when the entry name itself is safe.
                    var unixMode = (uint)(zipEntry.ExternalFileAttributes >> 16);
                    if ((unixMode & 0xF000) == 0xA000)
                    {
                        throw new IOException($"Symbolic link entry is not allowed: {entryFileName}");
                    }

                    // to remove the folder from the entry:- entryFileName = Path.GetFileName(entryFileName);
                    // Optionally match entrynames against a selection list here to skip as desired.
                    // The unpacked length is available in the zipEntry.Size property.
                    var buffer = new byte[4096]; // 4K is optimum
                    var zipStream = zipFile.GetInputStream(zipEntry);

                    // Manipulate the output filename here as desired.
                    var fullZipToPath = Path.Combine(destination, entryFileName);

                    // Ensure the destination path is within the target directory, using the OS's
                    // path comparison so a case-variant sibling can't escape a case-sensitive FS.
                    if (!Path.GetFullPath(fullZipToPath).StartsWith(Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, DiskProviderBase.PathStringComparison))
                    {
                        throw new IOException($"Entry is outside the target dir: {entryFileName}");
                    }

                    var directoryName = Path.GetDirectoryName(fullZipToPath);
                    if (directoryName.Length > 0)
                    {
                        Directory.CreateDirectory(directoryName);
                    }

                    // Unzip file in buffered chunks. This is just as fast as unpacking to a buffer the full size
                    // of the file, but does not waste memory.
                    // The "using" will close the stream even if an exception occurs.
                    using (var streamWriter = File.Create(fullZipToPath))
                    {
                        StreamUtils.Copy(zipStream, streamWriter, buffer);
                    }
                }
            }
        }

        private void ExtractTgz(string compressedFile, string destination)
        {
            using var inStream = File.OpenRead(compressedFile);
            using var gzipStream = new GZipInputStream(inStream);
            using var tarStream = new TarInputStream(gzipStream, System.Text.Encoding.UTF8);
            var fullDestination = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            TarEntry entry;

            while ((entry = tarStream.GetNextEntry()) != null)
            {
                if (entry.IsDirectory)
                {
                    continue;
                }

                if (entry.TarHeader.TypeFlag is TarHeader.LF_SYMLINK or TarHeader.LF_LINK)
                {
                    throw new IOException($"Link entry is not allowed: {entry.Name}");
                }

                var fullPath = Path.GetFullPath(Path.Combine(destination, entry.Name));

                if (!fullPath.StartsWith(fullDestination, DiskProviderBase.PathStringComparison))
                {
                    throw new IOException($"Entry is outside the target dir: {entry.Name}");
                }

                var directoryName = Path.GetDirectoryName(fullPath);

                if (directoryName.Length > 0)
                {
                    Directory.CreateDirectory(directoryName);
                }

                using var output = File.Create(fullPath);
                tarStream.CopyEntryContents(output);
            }
        }

        private void OnZipError(TestStatus status, string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                _logger.Error("File {0} failed zip validation. {1}", status.File.Name, message);
            }
        }
    }
}
