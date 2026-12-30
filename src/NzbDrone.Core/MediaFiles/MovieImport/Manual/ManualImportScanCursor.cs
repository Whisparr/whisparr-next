using System;
using System.Text.Json;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public class ManualImportScanCursor
    {
        public string RootPath { get; set; }
        public string LastPath { get; set; }

        public static string Encode(string rootPath, string lastPath)
        {
            var json = JsonSerializer.Serialize(new ManualImportScanCursor
            {
                RootPath = rootPath.CleanFilePath(),
                LastPath = lastPath.CleanFilePath()
            });

            return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
        }

        public static ManualImportScanCursor Decode(string cursor, string expectedRootPath)
        {
            if (string.IsNullOrWhiteSpace(cursor))
            {
                return null;
            }

            try
            {
                var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
                var decoded = JsonSerializer.Deserialize<ManualImportScanCursor>(json);

                if (decoded == null || string.IsNullOrWhiteSpace(decoded.LastPath))
                {
                    throw new BadRequestException("Invalid manual import scan cursor.");
                }

                if (!string.Equals(decoded.RootPath.CleanFilePath(), expectedRootPath.CleanFilePath(), DiskProviderBase.PathStringComparison))
                {
                    throw new BadRequestException("Manual import scan cursor belongs to a different folder.");
                }

                return decoded;
            }
            catch (FormatException)
            {
                throw new BadRequestException("Invalid manual import scan cursor.");
            }
            catch (JsonException)
            {
                throw new BadRequestException("Invalid manual import scan cursor.");
            }
        }
    }
}
