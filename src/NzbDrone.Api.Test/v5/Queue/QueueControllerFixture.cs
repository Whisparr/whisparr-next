using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Download.Pending;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Queue;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Queue;
using Whisparr.Http;

namespace NzbDrone.Api.Test.v5.Queue
{
    [Parallelizable(ParallelScope.Self)]
    public class QueueControllerFixture : TestBase<QueueController>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IQueueService>()
                .Setup(s => s.GetQueue())
                .Returns(new List<NzbDrone.Core.Queue.Queue>
                {
                    GivenQueueItem(1, "My Taboo Affair"),
                    GivenQueueItem(2, "Other Release"),
                    GivenQueueItem(3, null)
                });

            Mocker.GetMock<IPendingReleaseService>()
                .Setup(s => s.GetPendingQueue())
                .Returns(new List<NzbDrone.Core.Queue.Queue>());
        }

        [TestCase("contains", new[] { "Taboo" }, new[] { 1 })]
        [TestCase("notContains", new[] { "Taboo" }, new[] { 2, 3 })]
        [TestCase("startsWith", new[] { "My" }, new[] { 1 })]
        [TestCase("notStartsWith", new[] { "My" }, new[] { 2, 3 })]
        [TestCase("endsWith", new[] { "Affair" }, new[] { 1 })]
        [TestCase("notEndsWith", new[] { "Affair" }, new[] { 2, 3 })]
        [TestCase("equal", new[] { "My Taboo Affair" }, new[] { 1 })]
        [TestCase("notEqual", new[] { "My Taboo Affair" }, new[] { 2, 3 })]
        [TestCase("contains", new[] { "Taboo", "Other" }, new[] { 1, 2 })]
        [TestCase("notContains", new[] { "Taboo", "Other" }, new[] { 3 })]
        public void should_filter_queue_by_movie_title(string op, string[] titles, int[] expectedIds)
        {
            var result = Subject.GetQueue(
                new PagingRequestResource { Page = 1, PageSize = 10 },
                movieTitle: titles,
                movieTitleOp: new[] { op });

            result.Records.Select(r => r.MovieId).Should().BeEquivalentTo(expectedIds);
            result.TotalRecords.Should().Be(expectedIds.Length);
        }

        private static NzbDrone.Core.Queue.Queue GivenQueueItem(int id, string title)
        {
            return new NzbDrone.Core.Queue.Queue
            {
                Id = id,
                Title = "Release",
                Languages = new List<Language> { Language.English },
                TimeLeft = TimeSpan.FromMinutes(id),
                Movie = new Movie
                {
                    Id = id,
                    MovieMetadata = new MovieMetadata { Title = title }
                }
            };
        }
    }
}
