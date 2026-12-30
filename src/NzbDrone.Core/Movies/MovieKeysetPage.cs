using System.Collections.Generic;

namespace NzbDrone.Core.Movies
{
    public class MovieKeysetPage
    {
        public List<Movie> Movies { get; set; } = new List<Movie>();

        /// <summary>Id of the last row read in the keyset query, or null on the last page.</summary>
        public int? NextCursorId { get; set; }
    }
}
