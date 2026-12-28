using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.PagedFilters;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Performers;
using NzbDrone.Core.Movies.Studios;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.CustomFormats;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.PagedFilters
{
    [TestFixture]
    public class SqlTagFilterFixture : DbTest<MovieRepository, Movie>
    {
        [Test]
        public void movie_contains_tag_filter_pages_in_sql()
        {
            var profileId = GivenProfile();
            var first = GivenMovie(profileId, new HashSet<int> { 1, 2 });
            var second = GivenMovie(profileId, new HashSet<int> { 3 });
            GivenMovie(profileId, new HashSet<int>());

            var spec = new PagingSpec<Movie> { Page = 1, PageSize = 1 };
            TagsFilter.Apply(spec, JsonDocument.Parse("[2,3]").RootElement, "contains");

            Subject.GetPaged(spec);

            spec.TotalRecords.Should().Be(2);
            spec.Records.Should().ContainSingle();
            spec.Records.Single().Id.Should().BeOneOf(first.Id, second.Id);
        }

        [Test]
        public void movie_notcontains_tag_filter_pages_in_sql()
        {
            var profileId = GivenProfile();
            GivenMovie(profileId, new HashSet<int> { 1, 2 });
            GivenMovie(profileId, new HashSet<int> { 3 });
            var untagged = GivenMovie(profileId, new HashSet<int>());

            var spec = new PagingSpec<Movie> { Page = 1, PageSize = 10 };
            TagsFilter.Apply(spec, JsonDocument.Parse("[2,3]").RootElement, "notcontains");

            Subject.GetPaged(spec);

            spec.TotalRecords.Should().Be(1);
            spec.Records.Should().ContainSingle().Which.Id.Should().Be(untagged.Id);
        }

        [Test]
        public void performer_tag_filter_pages_in_sql()
        {
            var repository = Mocker.Resolve<PerformerRepository>();
            var tagged = Db.Insert(Builder<Performer>.CreateNew()
                .With(p => p.Id = 0)
                .With(p => p.ForeignId = System.Guid.NewGuid().ToString())
                .With(p => p.Aliases = new List<string>())
                .With(p => p.Tattoos = new List<string>())
                .With(p => p.Piercings = new List<string>())
                .With(p => p.Tags = new HashSet<int> { 2 })
                .BuildNew());
            Db.Insert(Builder<Performer>.CreateNew()
                .With(p => p.Id = 0)
                .With(p => p.ForeignId = System.Guid.NewGuid().ToString())
                .With(p => p.Aliases = new List<string>())
                .With(p => p.Tattoos = new List<string>())
                .With(p => p.Piercings = new List<string>())
                .With(p => p.Tags = new HashSet<int> { 9 })
                .BuildNew());

            var contains = new PagingSpec<Performer> { Page = 1, PageSize = 10 };
            TagsFilter.Apply(contains, JsonDocument.Parse("[2]").RootElement, "contains");
            repository.GetPaged(contains);

            contains.TotalRecords.Should().Be(1);
            contains.Records.Should().ContainSingle().Which.Id.Should().Be(tagged.Id);

            var notContains = new PagingSpec<Performer> { Page = 1, PageSize = 10 };
            TagsFilter.Apply(notContains, JsonDocument.Parse("[2]").RootElement, "notcontains");
            repository.GetPaged(notContains);

            notContains.TotalRecords.Should().Be(1);
            notContains.Records.Should().ContainSingle().Which.Id.Should().NotBe(tagged.Id);
        }

        [Test]
        public void studio_tag_filter_pages_in_sql()
        {
            var repository = Mocker.Resolve<StudioRepository>();
            var tagged = Db.Insert(Builder<Studio>.CreateNew()
                .With(s => s.Id = 0)
                .With(s => s.ForeignId = System.Guid.NewGuid().ToString())
                .With(s => s.Tags = new HashSet<int> { 2 })
                .BuildNew());
            Db.Insert(Builder<Studio>.CreateNew()
                .With(s => s.Id = 0)
                .With(s => s.ForeignId = System.Guid.NewGuid().ToString())
                .With(s => s.Tags = new HashSet<int> { 9 })
                .BuildNew());

            var contains = new PagingSpec<Studio> { Page = 1, PageSize = 10 };
            TagsFilter.Apply(contains, JsonDocument.Parse("[2]").RootElement, "contains");
            repository.GetPaged(contains);

            contains.TotalRecords.Should().Be(1);
            contains.Records.Should().ContainSingle().Which.Id.Should().Be(tagged.Id);

            var notContains = new PagingSpec<Studio> { Page = 1, PageSize = 10 };
            TagsFilter.Apply(notContains, JsonDocument.Parse("[2]").RootElement, "notcontains");
            repository.GetPaged(notContains);

            notContains.TotalRecords.Should().Be(1);
            notContains.Records.Should().ContainSingle().Which.Id.Should().NotBe(tagged.Id);
        }

        private int GivenProfile()
        {
            var profile = new QualityProfile
            {
                Items = Qualities.QualityFixture.GetDefaultQualities(Quality.Bluray1080p, Quality.DVD, Quality.HDTV720p),
                FormatItems = CustomFormatsTestHelpers.GetDefaultFormatItems(),
                MinFormatScore = 0,
                Cutoff = Quality.Bluray1080p.Id,
                Name = "TestProfile"
            };

            return Db.Insert(profile).Id;
        }

        private Movie GivenMovie(int profileId, HashSet<int> tags)
        {
            var metadata = Db.Insert(Builder<MovieMetadata>.CreateNew()
                .With(m => m.Id = 0)
                .With(m => m.ForeignId = System.Guid.NewGuid().ToString())
                .With(m => m.Title = "Title")
                .BuildNew());

            return Subject.Insert(Builder<Movie>.CreateNew()
                .With(m => m.Id = 0)
                .With(m => m.MovieMetadataId = metadata.Id)
                .With(m => m.QualityProfileId = profileId)
                .With(m => m.MovieFileId = 0)
                .With(m => m.Tags = tags)
                .BuildNew());
        }
    }
}
