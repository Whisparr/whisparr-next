using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Localization;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Aggregation;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.MetadataSource.SkyHook.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Manual
{
    [TestFixture]
    public class ManualImportServiceFixture : CoreTest<ManualImportService>
    {
        private static readonly string Folder = @"C:\Test\Unknown".AsOsAgnostic();

        [Test]
        public void should_return_nothing_for_an_unknown_download()
        {
            Subject.GetMediaFiles(null, "missing", null, true).Should().BeEmpty();
        }

        [Test]
        public void should_return_nothing_for_a_download_that_has_not_completed()
        {
            Mocker.GetMock<ITrackedDownloadService>()
                  .Setup(s => s.Find("downloading"))
                  .Returns(new TrackedDownload { DownloadItem = new DownloadClientItem() });

            Subject.GetMediaFiles(null, "downloading", null, true).Should().BeEmpty();

            Mocker.GetMock<IDiskProvider>().Verify(v => v.FolderExists(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_not_scan_a_missing_movie_folder()
        {
            var movie = new Movie { Id = 1, Path = @"C:\Test\Movies\Missing".AsOsAgnostic() };

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(movie.Id))
                  .Returns(movie);

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovie(movie.Id))
                  .Returns(new List<MovieFile>());

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(movie.Path))
                  .Returns(false);

            Subject.GetMediaFiles(movie.Id).Should().BeEmpty();

            Mocker.GetMock<IDiskScanService>().Verify(v => v.GetVideoFiles(It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void manual_import_for_scene_in_shared_folder_lists_owned_and_identified_files_only()
        {
            var studioFolder = @"C:\Test\Scenes\Studio".AsOsAgnostic();
            var scene = new Movie { Id = 1, Path = studioFolder };
            var owned = System.IO.Path.Combine(studioFolder, "owned.mp4");
            var identified = System.IO.Path.Combine(studioFolder, "identified.mp4");
            var sibling = System.IO.Path.Combine(studioFolder, "sibling.mp4");
            var unknown = System.IO.Path.Combine(studioFolder, "unknown.mp4");

            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(scene.Id)).Returns(scene);
            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovie(scene.Id))
                  .Returns(new List<MovieFile> { new() { Id = 5, RelativePath = "owned.mp4", Quality = new QualityModel(Quality.Unknown), Languages = new List<Language>() } });
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(studioFolder)).Returns(true);
            Mocker.GetMock<ISceneFolderLayout>().Setup(s => s.IsShared(scene)).Returns(true);
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.GetVideoFiles(studioFolder, false))
                  .Returns(new[] { owned, identified, sibling, unknown });
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.FilterPaths(studioFolder, It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()))
                  .Returns<string, IEnumerable<string>, bool>((_, paths, _) => paths.ToList());

            var siblingScene = new Movie { Id = 2, Path = studioFolder };

            Mocker.GetMock<ISharedFolderScanner>()
                  .Setup(s => s.IdentifyOwned(scene, It.Is<List<string>>(l => !l.Contains(owned))))
                  .Returns(new List<ImportDecision>
                  {
                      new(new LocalMovie { Path = identified, Movie = scene, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language>() }),
                      new(new LocalMovie { Path = sibling, Movie = siblingScene, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language>() })
                  });

            var items = Subject.GetMediaFiles(scene.Id);

            items.Select(i => i.Path).Should().BeEquivalentTo(new List<string> { owned, identified });
            items.Should().OnlyContain(i => i.Movie.Id == scene.Id);
        }

        [Test]
        public void shared_folder_does_not_resolve_to_a_scene_by_path()
        {
            GivenUnknownFiles("a.mp4");

            Mocker.GetMock<ISceneFolderLayout>().Setup(s => s.IsFlat(ItemType.Scene)).Returns(false);
            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.GetItemsInFolder(Folder))
                  .Returns(new List<MoviePathEntry> { new() { Id = 1, Path = Folder }, new() { Id = 2, Path = Folder } });
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByPath(Folder)).Returns(new Movie { Id = 1, Path = Folder });

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Should().ContainSingle().Which.Movie.Should().BeNull();
            Mocker.GetMock<IMovieService>().Verify(v => v.FindByPath(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void flat_format_does_not_resolve_to_a_scene_by_path()
        {
            GivenUnknownFiles("a.mp4");

            Mocker.GetMock<ISceneFolderLayout>().Setup(s => s.IsFlat(ItemType.Scene)).Returns(true);

            Subject.GetMediaFiles(Folder, null, null, true).Should().ContainSingle().Which.Movie.Should().BeNull();
            Mocker.GetMock<IMovieService>().Verify(v => v.FindByPath(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void movie_folder_still_resolves_by_path_when_only_the_jav_layout_is_flat()
        {
            GivenUnknownFiles("a.mp4");

            var movie = new Movie { Id = 1, Path = Folder };

            Mocker.GetMock<ISceneFolderLayout>().Setup(s => s.IsFlat(ItemType.Jav)).Returns(true);
            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.GetItemsInFolder(Folder))
                  .Returns(new List<MoviePathEntry> { new() { Id = 1, Path = Folder, ItemType = ItemType.Movie } });
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByPath(Folder)).Returns(movie);
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), movie, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns<List<string>, Movie, DownloadClientItem, ParsedMovieInfo, bool, bool>((paths, _, _, _, _, _) => new List<ImportDecision>
                  {
                      new(new LocalMovie { Path = paths[0], Movie = movie, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language>() })
                  });

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Should().ContainSingle().Which.Movie.Should().Be(movie);
            Mocker.GetMock<IMovieService>().Verify(v => v.FindByPath(Folder), Times.Once());
        }

        [Test]
        public void should_limit_flat_folder_to_configured_whisparr_folder_limit()
        {
            var files = GivenUnknownFiles("1.mp4", "2.mp4", "3.mp4", "4.mp4", "5.mp4");
            Mocker.GetMock<IConfigService>().SetupGet(s => s.WhisparrFolderLimit).Returns(3);

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Should().HaveCount(3);
            items.Select(i => i.Path).Should().BeEquivalentTo(files.Take(3));
            ExceptionVerification.ExpectedWarns(1);
        }

        [TestCase(0)]
        [TestCase(-5)]
        public void should_clamp_non_positive_folder_limit_to_one(int folderLimit)
        {
            GivenUnknownFiles("1.mp4", "2.mp4");
            Mocker.GetMock<IConfigService>().SetupGet(s => s.WhisparrFolderLimit).Returns(folderLimit);

            Subject.GetMediaFiles(Folder, null, null, true).Should().ContainSingle();
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_match_extensionless_plain_filename_to_library_title()
        {
            var files = GivenUnknownFiles("Example Title.mp4", "Example Title 2.mp4");
            var movie = new Movie { Id = 5, Path = @"C:\Test\Movies\Example".AsOsAgnostic() };

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByTitle("Example Title"))
                  .Returns(movie);
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), movie, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns<List<string>, Movie, DownloadClientItem, ParsedMovieInfo, bool, bool>((paths, m, _, _, _, _) =>
                      new List<ImportDecision>
                      {
                          new(new LocalMovie
                          {
                              Path = paths[0],
                              Movie = m,
                              Quality = new QualityModel(Quality.Unknown),
                              Languages = new List<Language>()
                          })
                      });

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Should().HaveCount(2);
            items.Single(i => i.Path == files[0]).Movie.Id.Should().Be(movie.Id);
            items.Single(i => i.Path == files[1]).Movie.Should().BeNull();
            items.Single(i => i.Path == files[1]).Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.UnknownMovie);
            Mocker.GetMock<IMovieService>().Verify(s => s.FindByTitle("Example Title"), Times.Once());
            Mocker.GetMock<IMovieService>().Verify(s => s.FindByTitle("Example Title.mp4"), Times.Never());
        }

        [Test]
        public void should_keep_possible_movies_when_extensionless_title_is_ambiguous()
        {
            GivenUnknownFiles("Bonus.mp4");
            var possibleMovies = new List<Movie>
            {
                new() { Id = 1, Title = "Bonus" },
                new() { Id = 2, Title = "Bonus" }
            };
            var localizedMessage = "Multiple possible items found matching: Bonus.mp4";

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByTitle("Bonus"))
                  .Throws(new MultipleMoviesFoundException(possibleMovies, "multiple"));
            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString("ManualImportMultiplePossibleMatches", It.IsAny<Dictionary<string, object>>()))
                  .Returns(localizedMessage);

            var item = Subject.GetMediaFiles(Folder, null, null, true).Should().ContainSingle().Subject;

            item.Movie.Should().BeNull();
            item.PossibleMovies.Select(m => m.Id).Should().BeEquivalentTo(new[] { 1, 2 });
            item.Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.UnknownMovie && r.Message == localizedMessage);
            Mocker.GetMock<IMovieService>().Verify(s => s.FindByTitle("Bonus"), Times.Once());
        }

        [Test]
        public void should_not_override_earlier_possible_movies_with_extensionless_title_guess()
        {
            GivenUnknownFiles("Bonus.mp4");
            var possibleMovies = new List<Movie>
            {
                new() { Id = 1, Title = "Bonus" },
                new() { Id = 2, Title = "Bonus" }
            };
            var localizedMessage = "Multiple possible items found matching: Bonus.mp4";

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie(It.IsAny<string>()))
                  .Throws(new MultipleMoviesFoundException(possibleMovies, "multiple"));
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByTitle("Bonus"))
                  .Returns(new Movie { Id = 3, Title = "Bonus" });
            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString("ManualImportMultiplePossibleMatches", It.IsAny<Dictionary<string, object>>()))
                  .Returns(localizedMessage);

            var item = Subject.GetMediaFiles(Folder, null, null, true).Should().ContainSingle().Subject;

            item.Movie.Should().BeNull();
            item.PossibleMovies.Select(m => m.Id).Should().BeEquivalentTo(new[] { 1, 2 });
            item.Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.UnknownMovie && r.Message == localizedMessage);
            Mocker.GetMock<IMovieService>().Verify(s => s.FindByTitle("Bonus"), Times.Never());
        }

        [Test]
        public void should_prefer_folder_movie_over_extensionless_title_guess()
        {
            GivenUnknownFiles("Bonus.mp4");
            var folderMovie = new Movie { Id = 1, Path = Folder };

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByPath(Folder))
                  .Returns(folderMovie);
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByTitle("Bonus"))
                  .Returns(new Movie { Id = 3, Title = "Bonus" });
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), folderMovie, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns(new List<ImportDecision>
                  {
                      new(new LocalMovie
                      {
                          Path = System.IO.Path.Combine(Folder, "Bonus.mp4"),
                          Movie = folderMovie,
                          Quality = new QualityModel(Quality.Unknown),
                          Languages = new List<Language>()
                      })
                  });

            var item = Subject.GetMediaFiles(Folder, null, null, true).Should().ContainSingle().Subject;

            item.Movie.Id.Should().Be(folderMovie.Id);
            Mocker.GetMock<IMovieService>().Verify(s => s.FindByTitle("Bonus"), Times.Never());
        }

        [Test]
        public void should_exclude_inline_bts_extra_when_folder_matches_movie()
        {
            var feature = System.IO.Path.Combine(Folder, "Movie (2020).mp4");
            var bts = System.IO.Path.Combine(Folder, "Movie (2020) - BTS.mp4");
            GivenUnknownFiles("Movie (2020).mp4", "Movie (2020) - BTS.mp4");
            var movie = new Movie { Id = 7, Path = Folder, MovieMetadata = new MovieMetadata { Title = "Movie" } };

            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.GetVideoFiles(Folder, true))
                  .Returns(new[] { feature, bts });
            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie(Path.GetFileName(Folder)))
                  .Returns(movie);

            List<string> passedToDecision = null;
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), movie, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Callback<List<string>, Movie, DownloadClientItem, ParsedMovieInfo, bool, bool>((files, _, _, _, _, _) => passedToDecision = files)
                  .Returns(new List<ImportDecision>());

            Subject.GetMediaFiles(Folder, null, null, true);

            passedToDecision.Should().Equal(feature);
        }

        [Test]
        public void should_keep_unmatched_lone_bts_file_in_manual_import()
        {
            GivenUnknownFiles("Movie (2020) - BTS.mp4");

            var item = Subject.GetMediaFiles(Folder, null, null, true).Should().ContainSingle().Subject;

            item.Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.UnknownMovie);
        }

        [Test]
        public void should_keep_scene_bts_file_when_folder_matches_scene()
        {
            var feature = System.IO.Path.Combine(Folder, "Studio - 2024-01-01 - Title.mp4");
            var bts = System.IO.Path.Combine(Folder, "Studio - 2024-01-01 - Title - BTS.mp4");
            GivenUnknownFiles("Studio - 2024-01-01 - Title.mp4", "Studio - 2024-01-01 - Title - BTS.mp4");
            var scene = new Movie { Id = 7, Path = Folder, MovieMetadata = new MovieMetadata { ItemType = ItemType.Scene } };

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(scene.Id))
                  .Returns(scene);
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.GetVideoFiles(Folder, true))
                  .Returns(new[] { feature, bts });

            List<string> passedToDecision = null;
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), scene, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Callback<List<string>, Movie, DownloadClientItem, ParsedMovieInfo, bool, bool>((files, _, _, _, _, _) => passedToDecision = files)
                  .Returns(new List<ImportDecision>());

            Subject.GetMediaFiles(Folder, null, scene.Id, true);

            passedToDecision.Should().Equal(feature, bts);
        }

        [Test]
        public void should_drop_extra_when_files_are_matched_one_at_a_time()
        {
            var feature = System.IO.Path.Combine(Folder, "Movie (2020).mp4");
            var bts = System.IO.Path.Combine(Folder, "Movie (2020) - BTS.mp4");
            GivenUnknownFiles("Movie (2020).mp4", "Movie (2020) - BTS.mp4");
            var movie = new Movie { Id = 7, Path = Folder, MovieMetadata = new MovieMetadata { ItemType = ItemType.Movie } };

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie("Movie (2020).mp4"))
                  .Returns(movie);
            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie("Movie (2020) - BTS.mp4"))
                  .Returns(movie);
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), movie, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns<List<string>, Movie, DownloadClientItem, ParsedMovieInfo, bool, bool>((files, m, _, _, _, _) =>
                      new List<ImportDecision>
                      {
                          new(new LocalMovie
                          {
                              Path = files[0],
                              Movie = m,
                              Quality = new QualityModel(Quality.Unknown),
                              Languages = new List<Language>()
                          })
                      });

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Should().ContainSingle().Which.Path.Should().Be(feature);
        }

        [Test]
        public void should_keep_scene_bts_file_when_files_are_matched_one_at_a_time()
        {
            var feature = System.IO.Path.Combine(Folder, "Studio - 2024-01-01 - Title.mp4");
            var bts = System.IO.Path.Combine(Folder, "Studio - 2024-01-01 - Title - BTS.mp4");
            GivenUnknownFiles("Studio - 2024-01-01 - Title.mp4", "Studio - 2024-01-01 - Title - BTS.mp4");
            var scene = new Movie { Id = 7, Path = Folder, MovieMetadata = new MovieMetadata { ItemType = ItemType.Scene } };

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie("Studio - 2024-01-01 - Title.mp4"))
                  .Returns(scene);
            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie("Studio - 2024-01-01 - Title - BTS.mp4"))
                  .Returns(scene);
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), scene, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns<List<string>, Movie, DownloadClientItem, ParsedMovieInfo, bool, bool>((files, m, _, _, _, _) =>
                      new List<ImportDecision>
                      {
                          new(new LocalMovie
                          {
                              Path = files[0],
                              Movie = m,
                              Quality = new QualityModel(Quality.Unknown),
                              Languages = new List<Language>()
                          })
                      });

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Select(i => i.Path).Should().Equal(feature, bts);
        }

        [Test]
        public void should_exclude_inline_extra_when_importing_by_movie_id()
        {
            var feature = System.IO.Path.Combine(Folder, "Movie (2020).mp4");
            var bts = System.IO.Path.Combine(Folder, "Movie (2020) - BTS.mp4");
            var movie = new Movie { Id = 7, Path = Folder, MovieMetadata = new MovieMetadata { ItemType = ItemType.Movie } };

            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IMediaFileService>().Setup(s => s.GetFilesByMovie(movie.Id)).Returns(new List<MovieFile>());
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(Folder)).Returns(true);
            Mocker.GetMock<ISceneFolderLayout>().Setup(s => s.IsShared(movie)).Returns(false);
            Mocker.GetMock<IDiskScanService>().Setup(s => s.GetVideoFiles(Folder, true)).Returns(new[] { feature, bts });
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.FilterPaths(Folder, It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()))
                  .Returns<string, IEnumerable<string>, bool>((_, paths, _) => paths.ToList());

            var items = Subject.GetMediaFiles(movie.Id);

            items.Should().ContainSingle().Which.Path.Should().Be(feature);
        }

        [Test]
        public void should_do_one_upstream_lookup_for_all_unknown_files_and_attach_candidates()
        {
            var files = GivenUnknownFiles("a.mp4", "b.mp4");
            var candidate = new FingerprintCandidate { SceneId = "s1", MovieId = 7 };
            IReadOnlyCollection<FileFingerprint> sent = null;

            Mocker.GetMock<IFingerprintLookupClient>()
                  .Setup(s => s.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), false))
                  .Callback<IReadOnlyCollection<FileFingerprint>, bool>((f, _) => sent = f)
                  .Returns<IReadOnlyCollection<FileFingerprint>, bool>((f, _) => f.ToDictionary(
                      x => x.Key,
                      x => new FingerprintLookupResult
                      {
                          Key = x.Key,
                          Status = FingerprintLookupStatus.Matched,
                          Candidates = new List<FingerprintCandidateResult> { new() { SceneId = "s1" } }
                      }));
            Mocker.GetMock<IFileMatchEvaluator>()
                  .Setup(s => s.BuildCandidates(It.IsAny<FingerprintLookupResult>()))
                  .Returns(new List<FingerprintCandidate> { candidate });

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Should().HaveCount(2);
            items.Should().OnlyContain(i => i.FingerprintCandidates.Count == 1 && i.FingerprintCandidates[0].SceneId == "s1");
            items.Should().OnlyContain(i => i.Rejections.Any(r => r.Reason == ImportRejectionReason.UnknownMovie));
            sent.Select(f => f.Key).Should().BeEquivalentTo(files);
            Mocker.GetMock<IFingerprintLookupClient>()
                  .Verify(v => v.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), false), Times.Once());
            Mocker.GetMock<IFingerprintLookupClient>()
                  .Verify(v => v.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), true), Times.Never());
        }

        [Test]
        public void should_return_items_without_candidates_when_the_lookup_throws()
        {
            GivenUnknownFiles("a.mp4");

            Mocker.GetMock<IFingerprintLookupClient>()
                  .Setup(s => s.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), false))
                  .Throws(new InvalidOperationException("boom"));

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Should().ContainSingle();
            items[0].FingerprintCandidates.Should().BeEmpty();
            items[0].Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.UnknownMovie);
        }

        [Test]
        public void should_not_look_up_files_without_an_oshash()
        {
            GivenUnknownFiles("a.mp4");

            Mocker.GetMock<IVideoHashService>()
                  .Setup(s => s.ComputeOsHash(It.IsAny<string>()))
                  .Returns((string)null);

            var items = Subject.GetMediaFiles(Folder, null, null, true);

            items.Should().ContainSingle();
            Mocker.GetMock<IFingerprintLookupClient>()
                  .Verify(v => v.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_surface_conflict_candidates_on_the_item()
        {
            var movie = new Movie { Id = 3, Path = Folder };
            var file = System.IO.Path.Combine(Folder, "a.mp4");
            var candidate = new FingerprintCandidate { SceneId = "other", MovieId = 9 };
            var localMovie = new LocalMovie
            {
                Path = file,
                Movie = movie,
                Quality = new QualityModel(Quality.Unknown),
                Languages = new List<Language>(),
                FingerprintCandidates = new List<FingerprintCandidate> { candidate }
            };

            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), movie, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns(new List<ImportDecision>
                  {
                      new(localMovie, new ImportRejection(ImportRejectionReason.FingerprintConflict, "conflict"))
                  });
            Mocker.GetMock<IConfigService>().SetupGet(s => s.WhisparrFolderLimit).Returns(100);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(Folder)).Returns(true);
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.GetVideoFiles(Folder, true))
                  .Returns(new[] { file });
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.FilterPaths(Folder, It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()))
                  .Returns<string, IEnumerable<string>, bool>((_, paths, _) => paths.ToList());

            var items = Subject.GetMediaFiles(Folder, null, movie.Id, true);

            items.Should().ContainSingle();
            items[0].FingerprintCandidates.Should().ContainSingle().Which.SceneId.Should().Be("other");
            items[0].Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.FingerprintConflict);
            Mocker.GetMock<IFingerprintLookupClient>()
                  .Verify(v => v.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_keep_a_cleared_release_group_when_reprocessing()
        {
            var (movie, path) = GivenReprocessableConflict();

            var item = Subject.ReprocessItem(path, null, movie.Id, string.Empty, new QualityModel(Quality.Unknown), new List<Language> { Language.English }, 0, movie.Id);

            item.ReleaseGroup.Should().BeEmpty();
        }

        [Test]
        public void should_parse_the_release_group_when_reprocessing_without_one()
        {
            var (movie, _) = GivenReprocessableConflict();
            var path = System.IO.Path.Combine(Folder, "Studio.24.01.15.Performer.Name.1080p.WEB-DL-GRP.mp4");

            var item = Subject.ReprocessItem(path, null, movie.Id, null, new QualityModel(Quality.Unknown), new List<Language> { Language.English }, 0, movie.Id);

            item.ReleaseGroup.Should().Be("GRP");
        }

        [Test]
        public void should_keep_the_fingerprint_conflict_when_reprocessing_the_same_scene()
        {
            var (movie, path) = GivenReprocessableConflict();

            var item = Reprocess(movie, path, movie.Id);

            item.Rejections.Should().ContainSingle(r => r.Reason == ImportRejectionReason.FingerprintConflict && r.Message == "conflict");
            item.FingerprintCandidates.Should().ContainSingle().Which.SceneId.Should().Be("other");
            item.FingerprintConflictMovieId.Should().Be(movie.Id);
        }

        [Test]
        public void should_drop_the_fingerprint_conflict_when_another_scene_was_picked()
        {
            var (movie, path) = GivenReprocessableConflict();

            var item = Reprocess(movie, path, movie.Id + 1);

            item.Rejections.Should().BeEmpty();
            item.FingerprintConflictMovieId.Should().BeNull();
            Mocker.GetMock<IFingerprintLookupClient>()
                  .Verify(v => v.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_not_look_up_on_reprocess_when_the_item_had_no_conflict()
        {
            var (movie, path) = GivenReprocessableConflict();

            var item = Reprocess(movie, path, null);

            item.Rejections.Should().BeEmpty();
            Mocker.GetMock<IFingerprintLookupClient>()
                  .Verify(v => v.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_clear_the_conflict_on_reprocess_when_the_hash_no_longer_contradicts_the_scene()
        {
            var (movie, path) = GivenReprocessableConflict();

            Mocker.GetMock<IFileMatchEvaluator>()
                  .Setup(s => s.Evaluate(It.IsAny<Movie>(), It.IsAny<FingerprintLookupResult>(), It.IsAny<double?>()))
                  .Returns(new FileMatchOutcome { Tier = MatchTier.Confirmed });

            Reprocess(movie, path, movie.Id).Rejections.Should().BeEmpty();
        }

        [Test]
        public void should_surface_the_upgrade_rejection_when_reprocessing()
        {
            var (movie, path) = GivenReprocessableConflict();
            const string message = "Not an upgrade for existing movie file. Existing quality: WEBDL-1080p. New Quality Bluray-576p.";

            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetDecision(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => new ImportDecision(lm,
                      new ImportRejection(ImportRejectionReason.NotQualityUpgrade, message)));

            var item = Reprocess(movie, path, null);

            item.Rejections.Should().ContainSingle(r => r.Reason == ImportRejectionReason.NotQualityUpgrade && r.Message == message);
        }

        [Test]
        public void should_surface_the_upgrade_rejection_when_listing_a_folder()
        {
            var movie = new Movie { Id = 3, Path = Folder };
            var file = System.IO.Path.Combine(Folder, "a.mp4");
            const string message = "Not an upgrade for existing movie file. Existing quality: WEBDL-1080p. New Quality Bluray-576p.";
            var localMovie = new LocalMovie { Path = file, Movie = movie, Quality = new QualityModel(Quality.Bluray576p) };

            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(Folder)).Returns(true);
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.GetVideoFiles(Folder, true))
                  .Returns(new[] { file });
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.FilterPaths(Folder, It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()))
                  .Returns<string, IEnumerable<string>, bool>((_, paths, _) => paths.ToList());
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), movie, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns(new List<ImportDecision>
                  {
                      new(localMovie, new ImportRejection(ImportRejectionReason.NotQualityUpgrade, message))
                  });

            var items = Subject.GetMediaFiles(Folder, null, movie.Id, true);

            items.Should().ContainSingle();
            items[0].Rejections.Should().ContainSingle(r => r.Reason == ImportRejectionReason.NotQualityUpgrade && r.Message == message);
        }

        [Test]
        public void should_import_a_quality_downgrade_despite_the_upgrade_rejection()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Movies\Scene".AsOsAgnostic() };
            movie.MovieFileId = 1;
            movie.MovieFile = new MovieFile { Quality = new QualityModel(Quality.WEBDL1080p, new Revision(version: 1)) };
            var path = System.IO.Path.Combine(Folder, "a.mp4");
            List<ImportDecision> imported = null;

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(path)).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => imported = d)
                  .Returns(new List<ImportResult>());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new()
                    {
                        Path = path,
                        MovieId = movie.Id,
                        Quality = new QualityModel(Quality.Bluray576p, new Revision(version: 1)),
                        Languages = new List<Language> { Language.English }
                    }
                }
            });

            imported.Should().ContainSingle();
            imported[0].Approved.Should().BeTrue();
            imported[0].LocalMovie.Quality.Quality.Should().Be(Quality.Bluray576p);
            Mocker.GetMock<IMakeImportDecision>().Verify(s => s.GetDecision(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()), Times.Never());
            Mocker.GetMock<IMakeImportDecision>().Verify(s => s.GetImportDecisions(It.IsAny<List<string>>(), It.IsAny<Movie>(), It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_import_with_the_manual_match_tier()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Movies\Scene".AsOsAgnostic() };
            var path = System.IO.Path.Combine(Folder, "a.mp4");
            List<ImportDecision> imported = null;

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(path)).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => imported = d)
                  .Returns(new List<ImportResult>());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new()
                    {
                        Path = path,
                        MovieId = movie.Id,
                        Quality = new QualityModel(Quality.Unknown),
                        Languages = new List<Language> { Language.English }
                    }
                }
            });

            imported.Should().ContainSingle();
            imported[0].LocalMovie.MatchTier.Should().Be(MatchTier.Manual);
        }

        [Test]
        public void should_read_unmapped_rows_once_and_remove_each_imported_files_row()
        {
            var movie = new Movie { Id = 3, Path = Folder };
            movie.MovieMetadata.Value.ItemType = ItemType.Scene;

            var a = System.IO.Path.Combine(Folder, "a.mp4");
            var b = System.IO.Path.Combine(Folder, "b.mp4");
            var rowA = new MovieFile { Id = 21, OriginalFilePath = a };
            var rowB = new MovieFile { Id = 22, OriginalFilePath = b };
            var other = new MovieFile { Id = 23, OriginalFilePath = System.IO.Path.Combine(Folder, "c.mp4") };

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Returns(new List<ImportResult>());
            Mocker.GetMock<IMediaFileRepository>()
                  .Setup(s => s.GetUnmappedFiles())
                  .Returns(new List<MovieFile> { rowA, rowB, other, new() { Id = 24 } });

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = a, MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } },
                    new() { Path = b, MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } }
                }
            });

            Mocker.GetMock<IMediaFileRepository>().Verify(v => v.GetUnmappedFiles(), Times.Once());
            Mocker.GetMock<IMediaFileRepository>().Verify(v => v.Delete(rowA), Times.Once());
            Mocker.GetMock<IMediaFileRepository>().Verify(v => v.Delete(rowB), Times.Once());
            Mocker.GetMock<IMediaFileRepository>().Verify(v => v.Delete(other), Times.Never());
        }

        [Test]
        public void should_import_untracked_files_in_per_movie_batches()
        {
            var movieA = new Movie { Id = 3, Path = @"C:\Test\Movies\A".AsOsAgnostic() };
            var movieB = new Movie { Id = 4, Path = @"C:\Test\Movies\B".AsOsAgnostic() };
            var batches = new List<List<ImportDecision>>();

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movieA.Id)).Returns(movieA);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movieB.Id)).Returns(movieB);
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => batches.Add(d))
                  .Returns(new List<ImportResult>());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = @"C:\Test\Unsorted\Bad.Boys.2006.part1.mkv", MovieId = movieA.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } },
                    new() { Path = @"C:\Test\Unsorted\Bad.Boys.2006.part2.mkv", MovieId = movieA.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } },
                    new() { Path = @"C:\Test\Unsorted\b1.mp4", MovieId = movieB.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } }
                }
            });

            batches.Should().HaveCount(2);
            batches.Should().ContainSingle(b => b.Count == 2 && b.All(d => d.LocalMovie.Movie.Id == movieA.Id));
            batches.Should().ContainSingle(b => b.Count == 1 && b.All(d => d.LocalMovie.Movie.Id == movieB.Id));
        }

        [Test]
        public void should_import_each_file_separately_when_not_a_stack_even_when_allowed()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Movies\A".AsOsAgnostic() };
            var calls = 0;

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => calls++)
                  .Returns(new List<ImportResult>());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = @"C:\Test\Unsorted\a1.mp4", MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } },
                    new() { Path = @"C:\Test\Unsorted\a2.mp4", MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } }
                }
            });

            calls.Should().Be(2);
        }

        [Test]
        public void should_import_colliding_suffix_files_separately_even_when_allowed()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Movies\A".AsOsAgnostic() };
            var calls = new List<int>();

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => calls.Add(d.Count))
                  .Returns(new List<ImportResult>());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = @"C:\Test\Unsorted\Movie.2011.CD1.DVD5.avi", MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } },
                    new() { Path = @"C:\Test\Unsorted\Movie.2011.CD2.DVD5.avi", MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } }
                }
            });

            calls.Should().BeEquivalentTo(new[] { 1, 1 });
        }

        [Test]
        public void should_import_in_place_files_without_upgrade_even_when_allowed()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Movies\A".AsOsAgnostic() };
            var calls = new List<(int Count, bool NewDownload)>();

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, nd, _, _) => calls.Add((d.Count, nd)))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => d.Select(x => new ImportResult(x)).ToList());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = Path.Combine(movie.Path, "a1.mp4"), MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } },
                    new() { Path = Path.Combine(movie.Path, "a2.mp4"), MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } }
                }
            });

            calls.Should().BeEquivalentTo<(int Count, bool NewDownload)>(new[] { (1, false), (1, false) });
        }

        [Test]
        public void should_import_in_place_scene_files_without_upgrade_even_when_allowed()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Scenes".AsOsAgnostic() };
            movie.MovieMetadata.Value.ItemType = ItemType.Scene;
            var calls = new List<(int Count, bool NewDownload)>();

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, nd, _, _) => calls.Add((d.Count, nd)))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => d.Select(x => new ImportResult(x)).ToList());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = Path.Combine(movie.Path, "a1.mp4"), MovieId = movie.Id, Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } }
                }
            });

            calls.Should().BeEquivalentTo<(int Count, bool NewDownload)>(new[] { (1, false) });
        }

        [Test]
        public void should_import_tracked_stack_in_a_single_call_when_allowed()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Movies\A".AsOsAgnostic() };
            var calls = new List<List<ImportDecision>>();
            GivenTrackedDownload("dl1");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => calls.Add(d))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => d.Select(x => new ImportResult(x)).ToList());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = @"C:\Test\Unsorted\Bad.Boys.2006.part1.mkv", MovieId = movie.Id, DownloadId = "dl1", Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } },
                    new() { Path = @"C:\Test\Unsorted\Bad.Boys.2006.part2.mkv", MovieId = movie.Id, DownloadId = "dl1", Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } }
                }
            });

            calls.Should().ContainSingle();
            calls[0].Should().HaveCount(2);
        }

        [Test]
        public void should_import_tracked_files_separately_when_not_a_stack()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Movies\A".AsOsAgnostic() };
            var calls = new List<List<ImportDecision>>();
            GivenTrackedDownload("dl1");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => calls.Add(d))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => d.Select(x => new ImportResult(x)).ToList());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = @"C:\Test\Unsorted\a1.mp4", MovieId = movie.Id, DownloadId = "dl1", Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } },
                    new() { Path = @"C:\Test\Unsorted\a2.mp4", MovieId = movie.Id, DownloadId = "dl1", Quality = new QualityModel(Quality.Unknown), Languages = new List<Language> { Language.English } }
                }
            });

            calls.Should().HaveCount(2);
        }

        [TestCase("firstGetMovie")]
        [TestCase("secondGetMovie")]
        [TestCase("findByTitle")]
        public void should_return_possible_movies_when_multiple_movies_match_file(string ambiguousStep)
        {
            var path = @"C:\Test\Unsorted\Movie.2020.mkv".AsOsAgnostic();
            var possibleMovies = new List<Movie>
            {
                new Movie { Id = 1, Title = "Movie", Year = 2020 },
                new Movie { Id = 2, Title = "Movie 2", Year = 2020 }
            };
            var exception = new MultipleMoviesFoundException(possibleMovies, "multiple");
            var localizedMessage = "Multiple possible items found matching: Movie.2020.mkv";

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(path))
                  .Returns(false);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(path))
                  .Returns(true);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFileSize(path))
                  .Returns(100);

            var getMovie = Mocker.GetMock<IParsingService>()
                                 .SetupSequence(s => s.GetMovie(It.IsAny<string>()));

            if (ambiguousStep == "firstGetMovie")
            {
                getMovie.Throws(exception);
            }
            else if (ambiguousStep == "secondGetMovie")
            {
                getMovie.Returns((Movie)null).Throws(exception);
            }
            else
            {
                getMovie.Returns((Movie)null);
            }

            var findByTitle = Mocker.GetMock<IMovieService>()
                                    .Setup(s => s.FindByTitle(It.IsAny<string>(), It.IsAny<int>()));

            if (ambiguousStep == "findByTitle")
            {
                findByTitle.Throws(exception);
            }
            else
            {
                findByTitle.Returns((Movie)null);
            }

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByPath(It.IsAny<string>()))
                  .Returns((Movie)null);

            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);

            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString("ManualImportMultiplePossibleMatches", It.IsAny<Dictionary<string, object>>()))
                  .Returns(localizedMessage);

            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.GetItemsInFolder(It.IsAny<string>()))
                  .Returns(new List<MoviePathEntry>());
            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.IsFlat(It.IsAny<ItemType>()))
                  .Returns(false);

            var result = Subject.GetMediaFiles(path, null, null, true);

            result.Should().HaveCount(1);
            result.Single().Movie.Should().BeNull();
            result.Single().PossibleMovies.Select(m => m.Id).Should().BeEquivalentTo(new[] { 1, 2 });
            result.Single().Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.UnknownMovie && r.Message == localizedMessage);
        }

        [Test]
        public void should_prefer_folder_movie_over_ambiguous_title_match()
        {
            var rootFolder = @"C:\Test\Movies\Movie (2020)".AsOsAgnostic();
            var path = Path.Combine(rootFolder, "Movie.2020.mkv");
            var possibleMovies = new List<Movie>
            {
                new Movie { Id = 1, Title = "Movie", Year = 2020 },
                new Movie { Id = 2, Title = "Movie", Year = 2020 }
            };
            var folderMovie = new Movie { Id = 1, Title = "Movie", Year = 2020, Path = rootFolder };

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(path))
                  .Returns(false);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(path))
                  .Returns(true);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFileSize(path))
                  .Returns(100);

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie(It.IsAny<string>()))
                  .Throws(new MultipleMoviesFoundException(possibleMovies, "multiple"));

            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.GetItemsInFolder(rootFolder))
                  .Returns(new List<MoviePathEntry>());
            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.IsFlat(It.IsAny<ItemType>()))
                  .Returns(false);

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByPath(rootFolder))
                  .Returns(folderMovie);

            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), folderMovie, It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns(new List<ImportDecision>
                  {
                      new ImportDecision(new LocalMovie
                      {
                          Path = path,
                          Movie = folderMovie,
                          Quality = new QualityModel(Quality.Unknown),
                          Languages = new List<Language> { Language.Unknown }
                      })
                  });

            var result = Subject.GetMediaFiles(path, null, null, true);

            result.Should().HaveCount(1);
            result.Single().Movie.Should().NotBeNull();
            result.Single().Movie.Id.Should().Be(folderMovie.Id);
            result.Single().PossibleMovies.Should().BeEmpty();
        }

        [Test]
        public void should_copy_folder_level_possible_movies_to_unresolved_files()
        {
            var rootFolder = @"C:\Test\Unsorted".AsOsAgnostic();
            var folder = Path.Combine(rootFolder, "Movie.2020");
            var file = Path.Combine(folder, "Movie.2020.mkv");
            var possibleMovies = new List<Movie>
            {
                new Movie { Id = 1, Title = "Movie", Year = 2020 },
                new Movie { Id = 2, Title = "Movie 2", Year = 2020 }
            };

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(folder))
                  .Returns(true);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(file))
                  .Returns(false);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFileSize(file))
                  .Returns(100);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetDirectories(folder))
                  .Returns(Array.Empty<string>());

            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.FilterPaths(It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()))
                  .Returns<string, IEnumerable<string>, bool>((_, paths, __) => paths?.ToList() ?? new List<string>());
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.GetVideoFiles(folder, false))
                  .Returns(new[] { file });

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie(It.IsAny<string>()))
                  .Returns((Movie)null);
            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetMovie("Movie.2020"))
                  .Throws(new MultipleMoviesFoundException(possibleMovies, "multiple"));

            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);

            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.GetItemsInFolder(It.IsAny<string>()))
                  .Returns(new List<MoviePathEntry>());
            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.IsFlat(It.IsAny<ItemType>()))
                  .Returns(false);

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByPath(It.IsAny<string>()))
                  .Returns((Movie)null);
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByTitle(It.IsAny<string>(), It.IsAny<int>()))
                  .Returns((Movie)null);

            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString("ManualImportMultiplePossibleMatches", It.IsAny<Dictionary<string, object>>()))
                  .Returns("Multiple possible items found matching: Movie.2020.mkv");

            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.WhisparrFolderLimit)
                  .Returns(100);

            var result = Subject.GetMediaFiles(folder, null, null, true);

            result.Should().HaveCount(1);
            result.Single().Movie.Should().BeNull();
            result.Single().PossibleMovies.Select(m => m.Id).Should().BeEquivalentTo(new[] { 1, 2 });
            result.Single().Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.UnknownMovie &&
                                                            r.Message == "Multiple possible items found matching: Movie.2020.mkv");
            ExceptionVerification.ExpectedWarns(1);
        }

        private List<string> GivenUnknownFiles(params string[] names)
        {
            var files = names.Select(n => System.IO.Path.Combine(Folder, n)).ToList();

            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.GetItemsInFolder(It.IsAny<string>()))
                  .Returns(new List<MoviePathEntry>());
            Mocker.GetMock<IConfigService>().SetupGet(s => s.WhisparrFolderLimit).Returns(100);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(Folder)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetDirectories(Folder)).Returns(Array.Empty<string>());
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.FilterPaths(Folder, It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()))
                  .Returns<string, IEnumerable<string>, bool>((_, paths, _) => paths.ToList());
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.GetVideoFiles(Folder, false))
                  .Returns(files.ToArray());
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IVideoHashService>()
                  .Setup(s => s.ComputeOsHash(It.IsAny<string>()))
                  .Returns<string>(p => "hash-" + System.IO.Path.GetFileName(p));

            return files;
        }

        private (Movie Movie, string Path) GivenReprocessableConflict()
        {
            var movie = new Movie { Id = 3, Path = @"C:\Test\Movies\Scene".AsOsAgnostic() };
            movie.MovieMetadata.Value.OriginalLanguage = Language.English;

            var path = System.IO.Path.Combine(Folder, "a.mp4");

            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(movie.Id)).Returns(movie);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetDecision(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => new ImportDecision(lm));
            Mocker.GetMock<IVideoHashService>().Setup(s => s.ComputeOsHash(path)).Returns("0123456789abcdef");
            Mocker.GetMock<IFingerprintLookupClient>()
                  .Setup(s => s.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), true))
                  .Returns(new Dictionary<string, FingerprintLookupResult> { { path, new FingerprintLookupResult { Status = FingerprintLookupStatus.Matched } } });
            Mocker.GetMock<IFileMatchEvaluator>()
                  .Setup(s => s.Evaluate(It.IsAny<Movie>(), It.IsAny<FingerprintLookupResult>(), It.IsAny<double?>()))
                  .Returns(new FileMatchOutcome
                  {
                      Tier = MatchTier.Conflict,
                      Conflict = true,
                      NeedsReview = true,
                      Candidates = new List<FingerprintCandidate> { new() { SceneId = "other" } }
                  });
            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString("FingerprintConflictRejection", It.IsAny<Dictionary<string, object>>()))
                  .Returns("conflict");

            return (movie, path);
        }

        private ManualImportItem Reprocess(Movie movie, string path, int? conflictMovieId)
        {
            return Subject.ReprocessItem(path, null, movie.Id, null, new QualityModel(Quality.Unknown), new List<Language> { Language.English }, 0, conflictMovieId);
        }

        private TrackedDownload GivenTrackedDownload(string downloadId)
        {
            var item = new DownloadClientItem
            {
                DownloadId = downloadId,
                OutputPath = new OsPath(@"C:\Test\Unsorted\Job".AsOsAgnostic())
            };

            var tracked = new TrackedDownload
            {
                DownloadItem = item,
                ImportItem = item,
                RemoteMovie = new RemoteMovie()
            };

            Mocker.GetMock<ITrackedDownloadService>()
                  .Setup(s => s.Find(downloadId))
                  .Returns(tracked);

            return tracked;
        }
    }
}
