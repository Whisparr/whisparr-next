using System.Collections.Generic;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Movies;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.ManualImport;
using Whisparr.Http.REST;

namespace NzbDrone.Api.Test.v5.ManualImport
{
    [TestFixture]
    public class AddAndImportControllerFixture : TestBase<ManualImportController>
    {
        [SetUp]
        public void SetUp()
        {
            Subject.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        }

        [Test]
        public void should_return_created_with_movie_and_command_id()
        {
            var movie = new Movie { Id = 11, MovieMetadata = new MovieMetadata { Title = "Scene", ForeignId = "uuid-1" } };

            Mocker.GetMock<IAddAndImportSceneService>()
                  .Setup(s => s.AddAndImport(It.IsAny<AddAndImportRequest>()))
                  .Returns(new AddAndImportResult
                  {
                      Movie = movie,
                      CommandId = 42,
                      StagedPath = "/media/.whisparr-staging/batch/scene.mp4"
                  });

            var response = Subject.AddAndImport(new AddAndImportRequestResource
            {
                Path = "/staging/scene.mp4",
                LookupTerm = "tpdb:uuid-1"
            });

            var created = response.Result.Should().BeOfType<ObjectResult>().Subject;
            created.StatusCode.Should().Be(StatusCodes.Status201Created);
            var resource = created.Value.Should().BeOfType<AddAndImportResource>().Subject;
            resource.Movie.Id.Should().Be(11);
            resource.CommandId.Should().Be(42);
            resource.StagedPath.Should().Be("/media/.whisparr-staging/batch/scene.mp4");
        }

        [Test]
        public void should_return_conflict_with_possible_movie_ids_on_ambiguous_match()
        {
            Mocker.GetMock<IAddAndImportSceneService>()
                  .Setup(s => s.AddAndImport(It.IsAny<AddAndImportRequest>()))
                  .Throws(new AmbiguousSceneMatchException("Multiple scenes match", new List<int> { 7, 9 }));

            var response = Subject.AddAndImport(new AddAndImportRequestResource
            {
                Path = "/staging/scene.mp4",
                PossibleMovieIds = new List<int> { 7, 9 }
            });

            var conflict = response.Result.Should().BeOfType<ConflictObjectResult>().Subject;
            conflict.Value.Should().BeEquivalentTo(new { possibleMovieIds = new List<int> { 7, 9 } });
        }

        [Test]
        public void should_reject_empty_body()
        {
            Assert.Throws<BadRequestException>(() => Subject.AddAndImport(null));
            Mocker.GetMock<IAddAndImportSceneService>()
                  .Verify(s => s.AddAndImport(It.IsAny<AddAndImportRequest>()), Times.Never());
        }

        [Test]
        public void should_map_request_and_response_resources()
        {
            var request = new AddAndImportRequestResource
            {
                Path = "/staging/scene.mp4",
                LookupTerm = "stash:uuid-1",
                MovieId = 7,
                PossibleMovieIds = new List<int> { 7, 9 },
                QualityProfileId = 3,
                Monitored = false,
                TargetDisk = "/mnt/media",
                ImportMode = ImportMode.Copy
            };

            var model = request.ToModel();

            model.Path.Should().Be("/staging/scene.mp4");
            model.LookupTerm.Should().Be("stash:uuid-1");
            model.MovieId.Should().Be(7);
            model.PossibleMovieIds.Should().Equal(7, 9);
            model.QualityProfileId.Should().Be(3);
            model.Monitored.Should().BeFalse();
            model.TargetDisk.Should().Be("/mnt/media");
            model.ImportMode.Should().Be(ImportMode.Copy);

            var result = new AddAndImportResult
            {
                Movie = new Movie { Id = 11, MovieMetadata = new MovieMetadata { Title = "Scene", ForeignId = "uuid-1" } },
                CommandId = 42,
                Rejections = new List<ImportRejection>
                {
                    new(ImportRejectionReason.NotQualityUpgrade, "below cutoff", RejectionType.Permanent)
                }
            };

            var resource = result.ToResource();

            resource.Movie.Id.Should().Be(11);
            resource.CommandId.Should().Be(42);
            resource.Rejections.Should().ContainSingle().Which.Reason.Should().Be("below cutoff");
        }
    }
}
