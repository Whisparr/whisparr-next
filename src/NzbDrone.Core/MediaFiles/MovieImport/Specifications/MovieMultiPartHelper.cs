using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common;

namespace NzbDrone.Core.MediaFiles.MovieImport.Specifications
{
    public static class MovieMultiPartHelper
    {
        private static readonly Regex[] MultiPartRegex = new[]
        {
            new Regex(@"(?<!^)(?<identifier>[ _.-]*(?:cd|dvd|p(?:(?:ar)?t)?|dis[ck])[ _.-]*[0-9]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexDefaults.Timeout),
            new Regex(@"(?<!^)(?<identifier>[ _.-]*(?:cd|dvd|p(?:(?:ar)?t)?|dis[ck])[ _.-]*[a-d]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexDefaults.Timeout),
        };

        public static IReadOnlyList<Regex> Regexes { get; } = Array.AsReadOnly(MultiPartRegex);

        public static bool IsMultiPartPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            return MultiPartRegex[0].IsMatch(path) || MultiPartRegex[1].IsMatch(path);
        }

        public static bool TryGetPartSuffix(string path, out string suffix)
        {
            suffix = null;

            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            // The part token is the last match: earlier tokens can also match the
            // pattern ("Money.Shot.2011.DVD9.cd1.avi" contains "dvd9" first), and
            // every part of a stack must get its own suffix.
            foreach (var regex in MultiPartRegex)
            {
                var matches = regex.Matches(path);

                if (matches.Count == 0)
                {
                    continue;
                }

                var identifier = matches[matches.Count - 1].Groups["identifier"].Value;

                if (string.IsNullOrWhiteSpace(identifier))
                {
                    continue;
                }

                suffix = Regex.Replace(identifier, "[ _.-]+", string.Empty).ToLowerInvariant();

                if (!string.IsNullOrWhiteSpace(suffix))
                {
                    return true;
                }
            }

            return false;
        }

        public static string GetStackKey(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return path;
            }

            foreach (var regex in MultiPartRegex)
            {
                if (regex.IsMatch(path))
                {
                    return regex.Replace(path, string.Empty);
                }
            }

            return path;
        }

        // True when the path shares its stripped base with another file in the set.
        // The bare regexes over-match (the "pa" in ".../whisparr/...", the "p 10"
        // in "Top.10.Babes.mkv"), so a lone match is never enough on its own.
        public static bool IsStackedFile(IEnumerable<string> siblingFiles, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || siblingFiles == null)
            {
                return false;
            }

            if (!IsMultiPartPath(path))
            {
                return false;
            }

            var key = GetStackKey(path);

            return siblingFiles.Where(f => !string.IsNullOrWhiteSpace(f))
                               .Select(GetStackKey)
                               .Count(k => k.Equals(key, StringComparison.Ordinal)) > 1;
        }

        // Keeps an existing part suffix when a file is renamed, so the parts of a
        // stack never collapse onto one name. Files without a suffix pass through.
        public static string WithPreservedPartSuffix(string currentFileName, string newFileName)
        {
            if (string.IsNullOrWhiteSpace(newFileName))
            {
                return newFileName;
            }

            // Match the name only: the extension itself can look like a part ("s1.mp4" ends in "p4").
            var currentName = Path.GetFileNameWithoutExtension(currentFileName ?? string.Empty);

            if (!TryGetPartSuffix(currentName, out var suffix))
            {
                return newFileName;
            }

            if (newFileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                newFileName.EndsWith("-" + suffix, StringComparison.OrdinalIgnoreCase))
            {
                return newFileName;
            }

            return $"{newFileName} - {suffix}";
        }
    }
}
