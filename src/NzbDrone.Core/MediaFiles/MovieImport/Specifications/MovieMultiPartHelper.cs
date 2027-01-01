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

                suffix = Regex.Replace(identifier, "[ _.-]+", string.Empty, RegexOptions.None, RegexDefaults.Timeout).ToLowerInvariant();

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

        // The stack keys of all files that belong to a stack: more than one member,
        // and every member carrying its own part suffix. Resolved from the names
        // once, so a rename can use it after the database has been updated.
        public static HashSet<string> GetStackedKeys(IEnumerable<string> paths)
        {
            return (paths ?? Enumerable.Empty<string>())
                   .Where(p => !string.IsNullOrWhiteSpace(p))
                   .GroupBy(GetStackKey)
                   .Where(g => g.Count() > 1 && HasDistinctPartSuffixes(g))
                   .Select(g => g.Key)
                   .ToHashSet();
        }

        // True when every member carries its own part suffix. Members without one
        // count as empty, so a plain "Movie.avi" next to "Movie-cd2.avi" still
        // stacks (their destinations differ), while two files with the same
        // suffix — like a repeated download token, or a duplicated path — do not.
        public static bool HasDistinctPartSuffixes(IEnumerable<string> paths)
        {
            var list = paths?.Where(p => !string.IsNullOrWhiteSpace(p)).ToList() ?? new List<string>();

            if (list.Count < 2)
            {
                return false;
            }

            var suffixes = new List<string>();

            foreach (var path in list)
            {
                TryGetPartSuffix(Path.GetFileNameWithoutExtension(path), out var suffix);
                suffixes.Add(suffix ?? string.Empty);
            }

            return suffixes.Distinct(StringComparer.OrdinalIgnoreCase).Count() == suffixes.Count;
        }

        // True when the folder holds another part of the same stack: same stripped
        // base, and every member carries its own part suffix (a missing suffix
        // counts as empty, so an unmarked first part still groups with its stack).
        // The suffix check is the guard: the bare regex alone over-matches
        // ("Top.10.Babes.mkv" matches "p 10", ".../whisparr/..." matches "pa"),
        // so neither check is sufficient on its own.
        public static bool IsStackedFile(IEnumerable<string> siblingFiles, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || siblingFiles == null)
            {
                return false;
            }

            var key = GetStackKey(path);
            var group = siblingFiles.Where(f => !string.IsNullOrWhiteSpace(f) && GetStackKey(f).Equals(key, StringComparison.Ordinal)).ToList();

            return group.Count > 1 && HasDistinctPartSuffixes(group);
        }

        // Returns the suffix token (" - part1") that a current file name would add to a built
        // name, so callers can reserve its length before title trimming.
        public static string GetPartSuffixToken(string currentFileName)
        {
            // Match the name only: the extension itself can look like a part ("s1.mp4" ends in "p4").
            var currentName = Path.GetFileNameWithoutExtension(currentFileName ?? string.Empty);

            return TryGetPartSuffix(currentName, out var suffix) ? $" - {suffix}" : null;
        }

        // Appends a precomputed part suffix token (" - part1") unless it is already present.
        public static string WithPartSuffixToken(string newFileName, string token)
        {
            if (string.IsNullOrWhiteSpace(newFileName) || string.IsNullOrWhiteSpace(token))
            {
                return newFileName;
            }

            var suffix = token.TrimStart(' ', '-');
            if (newFileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                newFileName.EndsWith("-" + suffix, StringComparison.OrdinalIgnoreCase))
            {
                return newFileName;
            }

            return newFileName + token;
        }

        // Keeps an existing part suffix when a file is renamed, so the parts of a
        // stack never collapse onto one name. Files without a suffix pass through.
        public static string WithPreservedPartSuffix(string currentFileName, string newFileName)
        {
            return WithPartSuffixToken(newFileName, GetPartSuffixToken(currentFileName));
        }
    }
}
