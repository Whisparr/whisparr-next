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

        public static Regex[] Regexes => MultiPartRegex;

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

            foreach (var regex in MultiPartRegex)
            {
                var match = regex.Match(path);
                if (match.Success)
                {
                    var identifier = match.Groups["identifier"].Value.Trim(' ', '.', '-', '_');

                    if (!string.IsNullOrWhiteSpace(identifier))
                    {
                        suffix = identifier.ToLowerInvariant();
                        return true;
                    }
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
    }
}
