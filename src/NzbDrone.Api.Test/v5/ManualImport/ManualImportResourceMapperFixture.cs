using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Movies;
using Whisparr.Api.V5.ManualImport;

namespace NzbDrone.Api.Test.v5.ManualImport
{
    [TestFixture]
    public class ManualImportResourceMapperFixture
    {
        [Test]
        public void should_map_possible_movie_ids()
        {
            var item = new ManualImportItem
            {
                Path = "/media/Movie.2020.mkv",
                PossibleMovies = new List<Movie>
                {
                    new Movie { Id = 7, Title = "Movie" },
                    new Movie { Id = 9, Title = "Movie 2" }
                }
            };

            var resource = item.ToResource();

            resource.PossibleMovieIds.Should().Equal(7, 9);
        }

        [Test]
        public void should_map_empty_possible_movie_ids_when_none_exist()
        {
            var resource = new ManualImportItem { Path = "/media/Movie.2020.mkv" }.ToResource();

            resource.PossibleMovieIds.Should().BeEmpty();
        }
    }
}
