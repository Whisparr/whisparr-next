using System;
using System.IO;
using NzbDrone.Common.Disk;

namespace NzbDrone.Core.MediaFiles
{
    public static class FileTypeInspector
    {
        private const int HeaderLength = 512;

        // Denylist of executable and archive headers. Media files should never begin with
        // these signatures, regardless of the extension on disk.
        public static string DetectDangerousSignature(IDiskProvider diskProvider, string path)
        {
            try
            {
                using var stream = diskProvider.OpenReadStream(path);

                return stream == null ? null : DetectDangerousSignature(stream);
            }
            catch (Exception)
            {
                // Unreadable files are handled by the normal import error path.
                return null;
            }
        }

        public static string DetectDangerousSignature(Stream stream)
        {
            Span<byte> header = stackalloc byte[HeaderLength];
            var read = stream.Read(header);

            if (read >= 2 && header[0] == 0x4D && header[1] == 0x5A)
            {
                return "Windows PE executable";
            }

            if (read >= 4 && header[0] == 0x7F && header[1] == 0x45 && header[2] == 0x4C && header[3] == 0x46)
            {
                return "Linux ELF executable";
            }

            if (read >= 4 &&
                ((header[0] == 0xFE && header[1] == 0xED && header[2] == 0xFA && header[3] is 0xCE or 0xCF) ||
                 (header[0] is 0xCE or 0xCF && header[1] == 0xFA && header[2] == 0xED && header[3] == 0xFE) ||
                 (header[0] == 0xCA && header[1] == 0xFE && header[2] == 0xBA && header[3] == 0xBE)))
            {
                return "Mach-O executable";
            }

            if (read >= 2 && header[0] == (byte)'#' && header[1] == (byte)'!')
            {
                return "script";
            }

            if (read >= 8 &&
                header[0] == 0x4C && header[1] == 0x00 && header[2] == 0x00 && header[3] == 0x00 &&
                header[4] == 0x01 && header[5] == 0x14 && header[6] == 0x02 && header[7] == 0x00)
            {
                return "Windows shortcut";
            }

            if (read >= 4 && header[0] == 0x50 && header[1] == 0x4B &&
                header[2] is 0x03 or 0x05 or 0x07 && header[3] is 0x04 or 0x06 or 0x08)
            {
                return "ZIP archive";
            }

            if (read >= 7 &&
                header[0] == 0x52 && header[1] == 0x61 && header[2] == 0x72 && header[3] == 0x21 &&
                header[4] == 0x1A && header[5] == 0x07 && header[6] is 0x00 or 0x01)
            {
                return "RAR archive";
            }

            if (read >= 6 &&
                header[0] == 0x37 && header[1] == 0x7A && header[2] == 0xBC &&
                header[3] == 0xAF && header[4] == 0x27 && header[5] == 0x1C)
            {
                return "7-Zip archive";
            }

            if (read >= 2 && header[0] == 0x1F && header[1] == 0x8B)
            {
                return "GZIP archive";
            }

            if (read >= 3 && header[0] == 0x42 && header[1] == 0x5A && header[2] == 0x68)
            {
                return "BZIP2 archive";
            }

            if (read >= 6 &&
                header[0] == 0xFD && header[1] == 0x37 && header[2] == 0x7A &&
                header[3] == 0x58 && header[4] == 0x5A && header[5] == 0x00)
            {
                return "XZ archive";
            }

            if (read >= 262 &&
                header[257] == (byte)'u' && header[258] == (byte)'s' && header[259] == (byte)'t' &&
                header[260] == (byte)'a' && header[261] == (byte)'r')
            {
                return "TAR archive";
            }

            return null;
        }
    }
}
