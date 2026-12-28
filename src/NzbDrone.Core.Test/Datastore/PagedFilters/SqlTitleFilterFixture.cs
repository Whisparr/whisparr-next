using System;
using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Blocklisting;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.PagedFilters;
using NzbDrone.Core.History;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.CustomFormats;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.PagedFilters
{
    [TestFixture]
    public class SqlTitleFilterFixture : DbTest<HistoryRepository, MovieHistory>
    {
        private Movie _taboo;
        private Movie _other;

        [SetUp]
        public void Setup()
        {
            var profile = Db.Insert(new QualityProfile
            {
                Items = Qualities.QualityFixture.GetDefaultQualities(Quality.Bluray1080p, Quality.DVD, Quality.HDTV720p),
                FormatItems = CustomFormatsTestHelpers.GetDefaultFormatItems(),
                MinFormatScore = 0,
                Cutoff = Quality.Bluray1080p.Id,
                Name = "TestProfile"
            });

            _taboo = GivenMovie(profile.Id, "My Taboo Affair");
            _other = GivenMovie(profile.Id, "Other Release");

            Subject.InsertMany(new[]
            {
                GivenHistory(_taboo.Id),
                GivenHistory(_other.Id)
            });

            var blocklist = Mocker.Resolve<BlocklistRepository>();
            blocklist.InsertMany(new[]
            {
                GivenBlocklist(_taboo.Id),
                GivenBlocklist(_other.Id)
            });
        }

        [TestCase("contains", new[] { "Taboo" }, true, false)]
        [TestCase("notcontains", new[] { "Taboo" }, false, true)]
        [TestCase("startsWith", new[] { "My" }, true, false)]
        [TestCase("notStartsWith", new[] { "My" }, false, true)]
        [TestCase("endsWith", new[] { "Affair" }, true, false)]
        [TestCase("notEndsWith", new[] { "Affair" }, false, true)]
        [TestCase("equal", new[] { "My Taboo Affair" }, true, false)]
        [TestCase("notEqual", new[] { "My Taboo Affair" }, false, true)]
        [TestCase("contains", new[] { "Taboo", "Other" }, true, true)]
        [TestCase("notcontains", new[] { "Taboo", "Other" }, false, false)]
        public void history_title_filter_runs_in_sql(string op, string[] terms, bool tabooMatches, bool otherMatches)
        {
            var spec = new PagingSpec<MovieHistory> { Page = 1, PageSize = 10 };
            StringFilter.Apply(spec, terms, op, h => h.Movie.MovieMetadata.Value.Title);

            Subject.GetPaged(spec, Array.Empty<int>(), Array.Empty<int>());

            var ids = spec.Records.Select(h => h.MovieId).ToList();
            ids.Contains(_taboo.Id).Should().Be(tabooMatches);
            ids.Contains(_other.Id).Should().Be(otherMatches);
            spec.TotalRecords.Should().Be((tabooMatches ? 1 : 0) + (otherMatches ? 1 : 0));
        }

        [TestCase("contains", new[] { "Taboo" }, true, false)]
        [TestCase("notcontains", new[] { "Taboo" }, false, true)]
        [TestCase("startsWith", new[] { "My" }, true, false)]
        [TestCase("endsWith", new[] { "Affair" }, true, false)]
        [TestCase("equal", new[] { "My Taboo Affair" }, true, false)]
        [TestCase("notEqual", new[] { "My Taboo Affair" }, false, true)]
        [TestCase("contains", new[] { "Taboo", "Other" }, true, true)]
        [TestCase("notcontains", new[] { "Taboo", "Other" }, false, false)]
        public void blocklist_title_filter_runs_in_sql(string op, string[] terms, bool tabooMatches, bool otherMatches)
        {
            var spec = new PagingSpec<Blocklist> { Page = 1, PageSize = 10 };
            StringFilter.Apply(spec, terms, op, b => b.Movie.MovieMetadata.Value.Title);

            Mocker.Resolve<BlocklistRepository>().GetPaged(spec);

            var ids = spec.Records.Select(b => b.MovieId).ToList();
            ids.Contains(_taboo.Id).Should().Be(tabooMatches);
            ids.Contains(_other.Id).Should().Be(otherMatches);
            spec.TotalRecords.Should().Be((tabooMatches ? 1 : 0) + (otherMatches ? 1 : 0));
        }

        private Movie GivenMovie(int profileId, string title)
        {
            var metadata = Db.Insert(Builder<MovieMetadata>.CreateNew()
                .With(m => m.Id = 0)
                .With(m => m.ForeignId = Guid.NewGuid().ToString())
                .With(m => m.Title = title)
                .BuildNew());

            return Db.Insert(Builder<Movie>.CreateNew()
                .With(m => m.Id = 0)
                .With(m => m.MovieMetadataId = metadata.Id)
                .With(m => m.QualityProfileId = profileId)
                .With(m => m.MovieFileId = 0)
                .BuildNew());
        }

        private static MovieHistory GivenHistory(int movieId)
        {
            return Builder<MovieHistory>.CreateNew()
                .With(h => h.Id = 0)
                .With(h => h.MovieId = movieId)
                .With(h => h.Quality = new QualityModel(Quality.HDTV720p))
                .With(h => h.Languages = new List<Language> { Language.English })
                .BuildNew();
        }

        private static Blocklist GivenBlocklist(int movieId)
        {
            return Builder<Blocklist>.CreateNew()
                .With(b => b.Id = 0)
                .With(b => b.MovieId = movieId)
                .With(b => b.Quality = new QualityModel(Quality.HDTV720p))
                .With(b => b.Languages = new List<Language> { Language.English })
                .BuildNew();
        }
    }
}
