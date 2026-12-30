using System;
using System.Globalization;
using System.Text;

namespace Whisparr.Api.V5.Movies.Helpers
{
    /// <summary>Base64url-encoded Movies.Id keyset cursor for GET /api/v5/movie.</summary>
    public static class MovieCursor
    {
        public const string HeaderName = "X-Next-Cursor";

        public static string Encode(int id)
        {
            var bytes = Encoding.UTF8.GetBytes(id.ToString(CultureInfo.InvariantCulture));
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public static bool TryDecode(string cursor, out int id)
        {
            id = 0;

            if (string.IsNullOrEmpty(cursor))
            {
                return true;
            }

            try
            {
                var base64 = cursor.Replace('-', '+').Replace('_', '/');
                base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');

                var text = Encoding.UTF8.GetString(Convert.FromBase64String(base64));

                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) || id <= 0)
                {
                    return false;
                }

                // Reject non-canonical encodings so an opaque cursor stays a stable key.
                if (!string.Equals(Encode(id), cursor, StringComparison.Ordinal))
                {
                    id = 0;
                    return false;
                }

                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
