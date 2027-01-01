using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Common;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Movies;

namespace NzbDrone.Core.MediaFiles
{
    /// <summary>
    /// Filters inline extra video names that are only recognized for movies. Unlike the shared
    /// FilterPaths pattern, these names are dropped only when the same folder also contains a
    /// video that is not an extra, so a lone "Title - BTS.mp4" remains importable and scenes/JAV
    /// released with the same suffix are untouched.
    /// </summary>
    public static class ExtraVideoFileFilter
    {
        private static readonly Regex ExtraNameRegex = new Regex(
            @"(?:\s*-\s*(?:bts|behind the scenes|trailer|sample)|[._](?:trailer|sample)|-(?:extra|clip|deletedscene))$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            RegexDefaults.Timeout);

        public static bool IsMovie(Movie movie)
        {
            return movie?.MovieMetadata?.Value?.ItemType == ItemType.Movie;
        }

        public static bool IsExtra(string path)
        {
            var fileName = Path.GetFileNameWithoutExtension(path);

            return fileName.IsNotNullOrWhiteSpace() && ExtraNameRegex.IsMatch(fileName);
        }

        public static bool HasFeature(IEnumerable<string> paths)
        {
            return paths?.Any(p => !IsExtra(p)) ?? false;
        }

        public static List<string> Filter(IEnumerable<string> paths, Movie movie)
        {
            var files = paths?.ToList();

            if (files == null || files.Count == 0 || !IsMovie(movie))
            {
                return files ?? new List<string>();
            }

            var result = new List<string>(files.Count);

            foreach (var group in files.GroupBy(f => Path.GetDirectoryName(f)))
            {
                var extras = group.Where(IsExtra).ToHashSet();

                // Keep every file in a folder with no obvious feature: the lone file may be the movie itself.
                result.AddRange(group.Any(f => !extras.Contains(f)) ? group.Where(f => !extras.Contains(f)) : group);
            }

            return result;
        }
    }
}
