using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NzbDrone.Common;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.MediaFiles
{
    public static class FileExtensions
    {
        private static readonly Regex FileExtensionRegex = new (@"\.[a-z0-9]{2,4}$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled,
            RegexDefaults.Timeout);

        // Unicode bidi overrides, direction marks and zero-width characters are commonly used
        // to disguise the real extension of a file ("movie.mkv\u202Eexe").
        private static readonly Regex DisguiseCharactersRegex = new ("[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]",
            RegexOptions.Compiled,
            RegexDefaults.Timeout);

        private static readonly Regex RarPartExtensionRegex = new (@"^\.r[0-9]{2}$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled,
            RegexDefaults.Timeout);

        private static readonly HashSet<string> UsenetExtensions = new HashSet<string>()
        {
            ".par2",
            ".nzb"
        };

        // Compound suffixes are checked before Path.GetExtension so the reported extension
        // matches the format used by the archive lists below.
        private static readonly string[] CompoundExtensions =
        {
            ".tar.bz2",
            ".tar.gz",
            ".tar.xz"
        };

        public static HashSet<string> ArchiveExtensions => new (StringComparer.OrdinalIgnoreCase)
        {
            ".7z",
            ".ace",
            ".bz2",
            ".cab",
            ".gz",
            ".hqx",
            ".r00",
            ".rar",
            ".sit",
            ".sitx",
            ".tar.bz2",
            ".tar.gz",
            ".tar",
            ".tar.xz",
            ".tb2",
            ".tbz2",
            ".tgz",
            ".uue",
            ".xpi",
            ".xz",
            ".zip"
        };

        // Archives are intentionally kept out of this set: they are governed by
        // FileExtensions.IsArchiveFile / FailDownloads.Archives so that releases which
        // legitimately ship an archive aren't treated as executables or malware.
        public static HashSet<string> DangerousExtensions => new (StringComparer.OrdinalIgnoreCase)
        {
            ".appref-ms",
            ".arj",
            ".application",
            ".chm",
            ".com",
            ".cpl",
            ".desktop",
            ".hta",
            ".jar",
            ".js",
            ".jse",
            ".lnk",
            ".lzh",
            ".msp",
            ".msi",
            ".php",
            ".pif",
            ".pl",
            ".ps1",
            ".py",
            ".rb",
            ".reg",
            ".scr",
            ".svg",
            ".vbe",
            ".vbs",
            ".zipx",
            ".wsf",
            ".wsh"
        };

        public static HashSet<string> ExecutableExtensions => new (StringComparer.OrdinalIgnoreCase)
        {
            ".apk",
            ".app",
            ".appimage",
            ".appx",
            ".bat",
            ".cmd",
            ".deb",
            ".dmg",
            ".elf",
            ".exe",
            ".gadget",
            ".msix",
            ".out",
            ".rpm",
            ".run",
            ".sh"
        };

        public static string RemoveFileExtension(string title)
        {
            title = FileExtensionRegex.Replace(title, m =>
            {
                var extension = m.Value.ToLower();
                if (MediaFileExtensions.Extensions.Contains(extension) || UsenetExtensions.Contains(extension))
                {
                    return string.Empty;
                }

                return m.Value;
            });

            return title;
        }

        public static string NormalizeFileName(string fileName)
        {
            if (fileName.IsNullOrWhiteSpace())
            {
                return fileName;
            }

            // Replace with a separator rather than deleting: "movie.mkv\u202Eexe" becomes
            // "movie.mkv.exe", so the real executable extension is still visible.
            return DisguiseCharactersRegex.Replace(fileName.Normalize(NormalizationForm.FormKC), ".");
        }

        public static string GetEffectiveExtension(string fileName)
        {
            if (fileName.IsNullOrWhiteSpace())
            {
                return string.Empty;
            }

            var normalized = NormalizeFileName(fileName).TrimEnd(' ', '.');

            foreach (var compound in CompoundExtensions)
            {
                if (normalized.EndsWith(compound, StringComparison.OrdinalIgnoreCase))
                {
                    return compound.ToLowerInvariant();
                }
            }

            return Path.GetExtension(normalized).ToLowerInvariant();
        }

        public static bool IsDangerousFile(string fileName)
        {
            return DangerousExtensions.Contains(GetEffectiveExtension(fileName));
        }

        public static bool IsExecutableFile(string fileName)
        {
            return ExecutableExtensions.Contains(GetEffectiveExtension(fileName));
        }

        public static bool IsArchiveFile(string fileName)
        {
            var extension = GetEffectiveExtension(fileName);

            return ArchiveExtensions.Contains(extension) || RarPartExtensionRegex.IsMatch(extension);
        }
    }
}
