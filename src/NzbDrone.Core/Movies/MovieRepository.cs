using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Dapper;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies.AlternativeTitles;
using NzbDrone.Core.Movies.Credits;
using NzbDrone.Core.Movies.Jav;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.Movies
{
    public interface IMovieRepository : IBasicRepository<Movie>
    {
        bool MoviePathExists(string path);
        List<Movie> FindByTitles(List<string> titles);
        IEnumerable<Movie> FindByIds(List<int> ids);
        Movie FindByImdbId(string imdbid);
        Movie FindByForeignId(string foreignId);
        Movie FindByJavCode(string code);
        List<Movie> FindByForeignIds(List<string> foreignIds);
        Movie FindByTpdbId(string tpdbid);
        List<Movie> FindByTpdbId(List<string> tpdbids);
        Movie FindByStashId(string stashId);
        Movie FindByTmdbId(int tmdbid);
        List<Movie> FindByTmdbId(List<int> tmdbids);
        List<Movie> FindByStudioAndDate(string studioForeignId, string date);
        List<Movie> GetByStudioForeignId(string studioForeignId);
        bool StudioHasSceneReleasedOn(string studioForeignId, DateTime day);
        List<Movie> FindByYear(ItemType itemType, int year);
        List<Movie> GetByPerformerForeignId(string performerForeignId);
        List<Movie> MoviesBetweenDates(DateTime start, DateTime end, bool includeUnmonitored);
        PagingSpec<Movie> MoviesWithoutFiles(PagingSpec<Movie> pagingSpec, HashSet<int> movieTags = null);
        List<Movie> GetMoviesByFileId(int fileId);
        List<Movie> GetMoviesByFileId(IEnumerable<int> fileId);
        List<Movie> GetMoviesByCollectionTmdbId(int collectionId);
        PagingSpec<Movie> MoviesWhereCutoffUnmet(PagingSpec<Movie> pagingSpec, List<QualitiesBelowCutoff> qualitiesBelowCutoff, HashSet<int> movieTags = null, List<int> quality = null);
        Movie FindByPath(string path);
        List<Movie> GetDeletedMovies();
        Dictionary<int, string> AllMoviePaths();
        List<MoviePathEntry> AllMoviePathEntries();
        List<MoviePathEntry> NonScenePathEntries();
        List<int> AllMovieIds();
        List<int> AllMovieIdsAddedSince(DateTime since);
        List<int> AllMovieIdsOrderByLastInfoSync();
        List<int> AllMovieTmdbIds();
        List<string> AllMovieTpdbIds();
        List<string> AllMovieStashIds();
        List<string> AllSceneForeignIds();
        List<string> FindSceneForeignIds(List<string> foreignIds);
        List<string> AllMovieForeignIds();
        Dictionary<int, List<int>> AllMovieTags();
        bool ExistsByMetadataId(int metadataId);
        HashSet<int> AllMovieWithCollectionsTmdbIds();
        void SetFileId(List<Movie> movies);
        List<Movie> SearchMovies(string cleanTitle, string foreignId);
        List<MovieTitleMatch> SearchMovieTitles(string cleanTitle, string foreignId);
        List<MovieTitleMatch> GetStudioTitles(string studioForeignId);
        List<MovieTitleMatch> GetMovieTitlesEndingWith(string lastWord);
        List<Movie> GetExisting(List<int> ids);
        MovieKeysetPage GetMoviesAfterId(int afterId, int limit);
        void SavePossibleDuplicates(IList<Movie> movies);
        List<Movie> GetMoviesNeedingPossibleDuplicatesCheck(DateTime staleBefore, int limit);
        List<int> FindMissingMovieIdsWithPossibleDuplicate(int? movieFileId, int? libraryMovieId);
        List<int> FindMissingMovieIdsBySceneIds(IReadOnlyCollection<string> sceneIds);
        void ClearPossibleDuplicatesCheckedAt(IReadOnlyCollection<int> movieIds);
    }

    public class MovieRepository : BasicRepository<Movie>, IMovieRepository
    {
        private const string SearchTitlesSql =
            "SELECT \"Movies\".\"Id\", \"MovieMetadata\".\"Title\", \"MovieMetadata\".\"CleanTitle\", \"MovieMetadata\".\"ItemType\", \"MovieMetadata\".\"ForeignId\", \"MovieMetadata\".\"Code\" " +
            "FROM \"Movies\" JOIN \"MovieMetadata\" ON \"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\" " +
            "WHERE \"MovieMetadata\".\"CleanTitle\" LIKE @Pattern OR \"MovieMetadata\".\"ForeignId\" = @ForeignId";

        // Codes are compared with case and the usual separators removed, the same as JavCode.Normalize
        private const string SearchTitlesOrCodeSql = SearchTitlesSql +
            " OR REPLACE(REPLACE(REPLACE(REPLACE(UPPER(\"MovieMetadata\".\"Code\"), '-', ''), ' ', ''), '_', ''), '.', '') LIKE @CodePrefix";

        private const string SqliteFileCandidatesSql =
            "SELECT \"Movies\".\"Id\" FROM \"Movies\" WHERE \"Movies\".\"MovieFileId\" = 0 " +
            "AND \"Movies\".\"PossibleDuplicates\" IS NOT NULL AND \"Movies\".\"PossibleDuplicates\" <> '[]' " +
            "AND EXISTS (SELECT 1 FROM json_each(\"Movies\".\"PossibleDuplicates\") AS elem " +
            "WHERE CAST(json_extract(elem.value, '$.movieFileId') AS INTEGER) = @MovieFileId)";

        private const string SqliteLibraryCandidatesSql =
            "SELECT \"Movies\".\"Id\" FROM \"Movies\" WHERE \"Movies\".\"MovieFileId\" = 0 " +
            "AND \"Movies\".\"PossibleDuplicates\" IS NOT NULL AND \"Movies\".\"PossibleDuplicates\" <> '[]' " +
            "AND EXISTS (SELECT 1 FROM json_each(\"Movies\".\"PossibleDuplicates\") AS elem " +
            "WHERE CAST(json_extract(elem.value, '$.libraryMovieId') AS INTEGER) = @LibraryMovieId)";

        private const string SqliteFileAndLibraryCandidatesSql =
            "SELECT \"Movies\".\"Id\" FROM \"Movies\" WHERE \"Movies\".\"MovieFileId\" = 0 " +
            "AND \"Movies\".\"PossibleDuplicates\" IS NOT NULL AND \"Movies\".\"PossibleDuplicates\" <> '[]' " +
            "AND EXISTS (SELECT 1 FROM json_each(\"Movies\".\"PossibleDuplicates\") AS elem " +
            "WHERE CAST(json_extract(elem.value, '$.movieFileId') AS INTEGER) = @MovieFileId " +
            "OR CAST(json_extract(elem.value, '$.libraryMovieId') AS INTEGER) = @LibraryMovieId)";

        private const string PostgresFileCandidatesSql =
            "SELECT \"Movies\".\"Id\" FROM \"Movies\" WHERE \"Movies\".\"MovieFileId\" = 0 " +
            "AND \"Movies\".\"PossibleDuplicates\" IS NOT NULL AND \"Movies\".\"PossibleDuplicates\" <> '[]' " +
            "AND EXISTS (SELECT 1 FROM jsonb_array_elements(\"Movies\".\"PossibleDuplicates\"::jsonb) AS elem " +
            "WHERE (elem.value->>'movieFileId')::int = @MovieFileId)";

        private const string PostgresLibraryCandidatesSql =
            "SELECT \"Movies\".\"Id\" FROM \"Movies\" WHERE \"Movies\".\"MovieFileId\" = 0 " +
            "AND \"Movies\".\"PossibleDuplicates\" IS NOT NULL AND \"Movies\".\"PossibleDuplicates\" <> '[]' " +
            "AND EXISTS (SELECT 1 FROM jsonb_array_elements(\"Movies\".\"PossibleDuplicates\"::jsonb) AS elem " +
            "WHERE (elem.value->>'libraryMovieId')::int = @LibraryMovieId)";

        private const string PostgresFileAndLibraryCandidatesSql =
            "SELECT \"Movies\".\"Id\" FROM \"Movies\" WHERE \"Movies\".\"MovieFileId\" = 0 " +
            "AND \"Movies\".\"PossibleDuplicates\" IS NOT NULL AND \"Movies\".\"PossibleDuplicates\" <> '[]' " +
            "AND EXISTS (SELECT 1 FROM jsonb_array_elements(\"Movies\".\"PossibleDuplicates\"::jsonb) AS elem " +
            "WHERE (elem.value->>'movieFileId')::int = @MovieFileId " +
            "OR (elem.value->>'libraryMovieId')::int = @LibraryMovieId)";

        private const string SqliteSceneIdsSql =
            "SELECT \"Movies\".\"Id\" FROM \"Movies\" " +
            "JOIN \"MovieMetadata\" ON \"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\" " +
            "WHERE \"Movies\".\"MovieFileId\" = 0 AND " +
            "(LOWER(\"MovieMetadata\".\"ForeignId\") IN (SELECT value FROM json_each(@SceneIds)) " +
            "OR LOWER(\"MovieMetadata\".\"TpdbId\") IN (SELECT value FROM json_each(@SceneIds)))";

        private const string PostgresSceneIdsSql =
            "SELECT \"Movies\".\"Id\" FROM \"Movies\" " +
            "JOIN \"MovieMetadata\" ON \"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\" " +
            "WHERE \"Movies\".\"MovieFileId\" = 0 AND " +
            "(LOWER(\"MovieMetadata\".\"ForeignId\") IN (SELECT jsonb_array_elements_text(@SceneIds::jsonb)) " +
            "OR LOWER(\"MovieMetadata\".\"TpdbId\") IN (SELECT jsonb_array_elements_text(@SceneIds::jsonb)))";

        private const string SqliteClearPossibleDuplicatesSql =
            "UPDATE \"Movies\" SET \"PossibleDuplicates\" = NULL, \"PossibleDuplicatesCheckedAt\" = NULL " +
            "WHERE \"Id\" IN (SELECT value FROM json_each(@Ids))";

        private const string PostgresClearPossibleDuplicatesSql =
            "UPDATE \"Movies\" SET \"PossibleDuplicates\" = NULL, \"PossibleDuplicatesCheckedAt\" = NULL " +
            "WHERE \"Id\" IN (SELECT jsonb_array_elements_text(@Ids::jsonb)::int)";

        // MovieFiles.MediaInfo holds the full ffprobe dump (~7KB a row) that no paged consumer
        // renders, so the file columns are listed explicitly instead of "MovieFiles".*. Built
        // from the mapper rather than hardcoded so a new column can't silently go missing.
        private static readonly string _pagedMovieFileColumns = BuildPagedMovieFileColumns();

        private readonly IQualityProfileRepository _profileRepository;
        private readonly IAlternativeTitleRepository _alternativeTitleRepository;

        public MovieRepository(IMainDatabase database,
                               IQualityProfileRepository profileRepository,
                               IAlternativeTitleRepository alternativeTitleRepository,
                               IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
            _profileRepository = profileRepository;
            _alternativeTitleRepository = alternativeTitleRepository;
        }

        public override PagingSpec<Movie> GetPaged(PagingSpec<Movie> pagingSpec)
        {
            // Phase 1 reads only Movies.Id with the same filters/sort/page. Sorting and
            // paging over 1M+ rows must not drag the MovieMetadata TOAST columns
            // (Images, Recommendations, Overview) through the sort.
            var ids = GetPagedRecords(PagedBuilder(), pagingSpec, PagedIdsQuery).Select(m => m.Id).ToList();

            // Phase 2 hydrates just the page by PK, preserving the page order.
            // PagedQueryWithFile still excludes MovieFile.MediaInfo.
            pagingSpec.Records = ids.Count == 0 ? new List<Movie>() : HydratePagedPage(ids);
            pagingSpec.TotalRecords = GetPagedRecordCount(PagedBuilder().SelectCount(), pagingSpec);

            return pagingSpec;
        }

        public IEnumerable<Movie> FindByIds(List<int> ids)
        {
            // the skips the join on profile and alternative title and populates manually
            // to avoid repeatedly deserializing the same profile / movie
            var builder = new SqlBuilder(_database.DatabaseType)
                .LeftJoin<Movie, MovieFile>((m, f) => m.MovieFileId == f.Id)
                .LeftJoin<Movie, MovieMetadata>((m, f) => m.MovieMetadataId == f.Id)
                .Where<Movie>(m => ids.Contains(m.Id));

            var profiles = _profileRepository.All().ToDictionary(x => x.Id);
            var alternativeTitles = _alternativeTitleRepository.All()
                .GroupBy(x => x.MovieMetadataId)
                .ToDictionary(x => x.Key, y => y.ToList());

            var data = _database.QueryJoined<Movie, MovieFile, MovieMetadata>(
                builder,
                (movie, file, metadata) =>
                {
                    movie.MovieFile = file;
                    movie.MovieMetadata = metadata;
                    movie.QualityProfile = profiles.ContainsKey(movie.QualityProfileId) ? profiles[movie.QualityProfileId] : profiles.First().Value;

                    if (alternativeTitles.TryGetValue(movie.MovieMetadataId, out var altTitles))
                    {
                        movie.MovieMetadata.Value.AlternativeTitles = altTitles;
                    }

                    return movie;
                });

            return data;
        }

        public List<Movie> FindByForeignIds(List<string> foreignIds)
        {
            if (foreignIds == null || foreignIds.Count == 0)
            {
                return new List<Movie>();
            }

            return Query(x => foreignIds.Contains(x.MovieMetadata.Value.ForeignId));
        }

        public override IEnumerable<Movie> All()
        {
            // the skips the join on profile and alternative title and populates manually
            // to avoid repeatedly deserializing the same profile / movie
            var builder = new SqlBuilder(_database.DatabaseType)
                .LeftJoin<Movie, MovieMetadata>((m, f) => m.MovieMetadataId == f.Id)
                .LeftJoin<Movie, MovieFile>((m, f) => m.MovieFileId == f.Id);

            var qualityProfiles = _profileRepository.All().ToDictionary(x => x.Id);
            var alternativeTitles = _alternativeTitleRepository.All()
                .GroupBy(x => x.MovieMetadataId)
                .ToDictionary(x => x.Key, y => y.ToList());

            return _database.QueryJoined<Movie, MovieMetadata, MovieFile>(
                builder,
                (movie, metadata, file) =>
                {
                    movie.MovieMetadata = metadata;
                    movie.MovieFile = file;

                    // Check Quality Key exists
                    if (!qualityProfiles.ContainsKey(movie.QualityProfileId))
                    {
                        // Correct any bad Quality Profiles
                        var defaultProfile = qualityProfiles.FirstOrDefault(x => x.Value.Fallback).Value ?? qualityProfiles.First().Value;
                        movie.QualityProfileId = defaultProfile.Id;
                    }

                    movie.QualityProfile = qualityProfiles[movie.QualityProfileId];

                    if (alternativeTitles.TryGetValue(movie.MovieMetadataId, out var altTitles))
                    {
                        movie.MovieMetadata.Value.AlternativeTitles = altTitles;
                    }

                    return movie;
                });
        }

        public bool MoviePathExists(string path)
        {
            return Query(x => x.Path == path).Any();
        }

        public List<Movie> FindByTitles(List<string> titles)
        {
            var distinct = titles.Distinct().ToList();

            var results = new List<Movie>();

            results.AddRange(FindByMovieTitles(distinct));
            results.AddRange(FindByAltTitles(distinct));

            return results.DistinctBy(x => x.Id).ToList();
        }

        public List<Movie> FindByStudioAndDate(string studioForeignId, string date)
        {
            var builder = new SqlBuilder(_database.DatabaseType)
                .Join<Movie, QualityProfile>((m, p) => m.QualityProfileId == p.Id)
                .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
                .LeftJoin<Movie, MovieFile>((m, f) => m.Id == f.MovieId)
                .Where<MovieMetadata>(x => x.StudioForeignId == studioForeignId && x.ReleaseDate == date);

            return _database.QueryJoined<Movie, QualityProfile, MovieMetadata, MovieFile>(
                builder,
                (movie, profile, metadata, file) =>
                {
                    movie.QualityProfile = profile;
                    movie.MovieMetadata = metadata;
                    movie.MovieFile = file;

                    return movie;
                }).AsList();
        }

        public List<Movie> GetByStudioForeignId(string studioForeignId)
        {
            var builder = new SqlBuilder(_database.DatabaseType)
                .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
                .Where<MovieMetadata>(x => x.StudioForeignId == studioForeignId);

            return PagedQuery(builder).AsList();
        }

        // ReleaseDateUtc holds midnight UTC of the release day. The bounds are UTC so the parameter converter doesn't shift them.
        public bool StudioHasSceneReleasedOn(string studioForeignId, DateTime day)
        {
            var start = DateTime.SpecifyKind(day.Date, DateTimeKind.Utc);
            var end = start.AddDays(1);

            var sql = new SqlBuilder(_database.DatabaseType)
                .Select("\"MovieMetadata\".\"Id\"")
                .Join<Movie, MovieMetadata>((m, mm) => m.MovieMetadataId == mm.Id)
                .Where<MovieMetadata>(x => x.StudioForeignId == studioForeignId && x.ReleaseDateUtc >= start && x.ReleaseDateUtc < end)
                .AddSelectTemplate(typeof(Movie));

            using (var conn = _database.OpenConnection())
            {
                return conn.QueryFirstOrDefault<int?>(sql.RawSql, sql.Parameters).HasValue;
            }
        }

        public List<Movie> FindByYear(ItemType itemType, int year)
        {
            // Join the file the movie POINTS AT, not every file of the movie: a multi-file
            // movie (#146) would otherwise come back once per file, and the identical
            // duplicate candidates trip FindFuzzyMovieByYear's ambiguity margin
            // (whisparr/whisparr-next#178).
            var builder = new SqlBuilder(_database.DatabaseType)
                .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
                .LeftJoin<Movie, MovieFile>((m, f) => m.MovieFileId == f.Id)
                .Where<MovieMetadata>(x => x.ItemType == itemType && x.Year == year);

            var profiles = _profileRepository.All().ToDictionary(x => x.Id);

            // Release decisions dereference the profile, so fall back the way All() does
            // when a movie points at a profile that no longer exists, rather than leave it null.
            var fallbackProfile = profiles.Values.FirstOrDefault(x => x.Fallback) ?? profiles.Values.FirstOrDefault();

            // Decision specs read MovieFile.Quality/ReleaseGroup, never MediaInfo, so the file
            // columns are selected explicitly without the ~7KB MediaInfo blob that rides along
            // on every fuzzy-match attempt (whisparr/whisparr-next#178).
            var sql = builder
                .Select($"\"{_table}\".*, \"MovieMetadata\".*, {_pagedMovieFileColumns}")
                .AddSelectTemplate(typeof(Movie));

            return _database.Query<Movie, MovieMetadata, MovieFile, Movie>(
                sql.RawSql,
                (movie, metadata, file) =>
                {
                    movie.MovieMetadata = metadata;
                    movie.MovieFile = file;
                    movie.QualityProfile = profiles.TryGetValue(movie.QualityProfileId, out var profile) ? profile : fallbackProfile;

                    return movie;
                },
                sql.Parameters).ToList();
        }

        public List<Movie> GetByPerformerForeignId(string performerForeignId)
        {
            var builder = new SqlBuilder(_database.DatabaseType)
                .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
                .Join<MovieMetadata, Credit>((m, p) => m.Id == p.MovieMetadataId)
                .Where<Credit>(x => x.PerformerForeignId == performerForeignId);

            return PagedQuery(builder).AsList();
        }

        public Movie FindByTpdbId(string tpdbid)
        {
            return Query(x => x.MovieMetadata.Value.TpdbId == tpdbid).FirstOrDefault();
        }

        public List<Movie> FindByTpdbId(List<string> tpdbids)
        {
            return Query(x => tpdbids.Contains(x.MovieMetadata.Value.TpdbId));
        }

        public Movie FindByStashId(string stashId)
        {
            return Query(x => x.MovieMetadata.Value.StashId == stashId).FirstOrDefault();
        }

        public Movie FindByImdbId(string imdbid)
        {
            var imdbIdWithPrefix = Parser.Parser.NormalizeImdbId(imdbid);
            return imdbIdWithPrefix == null ? null : Query(x => x.MovieMetadata.Value.ImdbId == imdbIdWithPrefix).FirstOrDefault();
        }

        public Movie FindByTmdbId(int tmdbid)
        {
            return Query(x => x.MovieMetadata.Value.TmdbId == tmdbid).FirstOrDefault();
        }

        public List<Movie> FindByTmdbId(List<int> tmdbids)
        {
            return Query(x => tmdbids.Contains(x.MovieMetadata.Value.TmdbId));
        }

        public Movie FindByForeignId(string foreignId)
        {
            return Query(x => x.MovieMetadata.Value.ForeignId == foreignId).FirstOrDefault();
        }

        public List<Movie> GetDeletedMovies()
        {
            // Joins only the metadata, like All(), so a dangling quality profile can't hide a removed item
            var builder = new SqlBuilder(_database.DatabaseType)
                .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
                .Where<MovieMetadata>(x => x.Status == MovieStatusType.Deleted);

            return PagedQuery(builder).AsList();
        }

        // ItemType is filtered here, not in SQL: with it in the WHERE, SQLite picks the ItemType index and reads every JAV
        // row (~0.2s on 28k) instead of looking the code up by its index (~1ms). Download checks run this for every queue item.
        public Movie FindByJavCode(string code)
        {
            return Query(x => x.MovieMetadata.Value.Code == code).FirstOrDefault(m => m.MovieMetadata.Value.ItemType == ItemType.Jav);
        }

        public List<Movie> GetMoviesByFileId(int fileId)
        {
            return Query(x => x.MovieFileId == fileId);
        }

        public List<Movie> GetMoviesByFileId(IEnumerable<int> fileId)
        {
            return Query(x => fileId.Contains(x.MovieFileId));
        }

        public List<Movie> GetMoviesByCollectionTmdbId(int collectionId)
        {
            return Query(x => x.MovieMetadata.Value.CollectionTmdbId == collectionId);
        }

        public List<Movie> MoviesBetweenDates(DateTime start, DateTime end, bool includeUnmonitored)
        {
            var builder = Builder()
                .Where<Movie>(m => m.MovieMetadata.Value.ReleaseDateUtc >= start && m.MovieMetadata.Value.ReleaseDateUtc <= end);

            if (!includeUnmonitored)
            {
                // The explicit comparison is required: WhereBuilder cannot translate a bare
                // boolean member and throws "WhereBuilder requires a concrete condition".
#pragma warning disable S1125
                builder.Where<Movie>(x => x.Monitored == true);
#pragma warning restore S1125
            }

            return Query(builder);
        }

        public SqlBuilder MoviesWithoutFilesBuilder(HashSet<int> movieTags = null)
        {
            var builder = Builder()
                .Where<Movie>(x => x.MovieFileId == 0)
                .Where<Movie>(m => m.MovieMetadata.Value.Year > 0);

            if (movieTags is { Count: > 0 })
            {
                builder = builder.Where(BuildMovieTagsWhereClause(movieTags));
            }

            return builder
                .GroupBy<Movie>(m => m.Id)
                .GroupBy<MovieMetadata>(m => m.Id);
        }

        public PagingSpec<Movie> MoviesWithoutFiles(PagingSpec<Movie> pagingSpec, HashSet<int> movieTags = null)
        {
            pagingSpec.Records = GetPagedRecords(MoviesWithoutFilesBuilder(movieTags), pagingSpec, PagedQuery);
            pagingSpec.TotalRecords = GetPagedRecordCount(MoviesWithoutFilesBuilder(movieTags).SelectCountDistinct<Movie>(x => x.Id), pagingSpec);

            return pagingSpec;
        }

        public SqlBuilder MoviesWhereCutoffUnmetBuilder(List<QualitiesBelowCutoff> qualitiesBelowCutoff, HashSet<int> movieTags = null, List<int> qualities = null, bool joinQualityRanks = false)
        {
            var builder = Builder()
                .Where<Movie>(x => x.MovieFileId != 0)
                .Where(BuildQualityCutoffWhereClause(qualitiesBelowCutoff));

            if (movieTags is { Count: > 0 })
            {
                builder = builder.Where(BuildMovieTagsWhereClause(movieTags));
            }

            if (qualities is { Count: > 0 })
            {
                builder = builder.Where(BuildQualityFilterWhereClause(qualities));
            }

            builder = builder
                .GroupBy<Movie>(m => m.Id)
                .GroupBy<MovieMetadata>(m => m.Id);

            if (joinQualityRanks)
            {
                builder.LeftJoin(QualityRankJoin.Build(_database.DatabaseType, "MovieFiles", "Movies"));
            }

            return builder;
        }

        public PagingSpec<Movie> MoviesWhereCutoffUnmet(PagingSpec<Movie> pagingSpec, List<QualitiesBelowCutoff> qualitiesBelowCutoff, HashSet<int> movieTags = null, List<int> quality = null)
        {
            var sortingByQuality = string.Equals(pagingSpec.SortKey, "quality", StringComparison.OrdinalIgnoreCase);

            // The rows are grouped by movie, so the rank has to be aggregated rather than selected.
            var customSortExpression = sortingByQuality ? $"MAX({QualityRankJoin.SortExpression})" : null;

            pagingSpec.Records = GetPagedRecords(MoviesWhereCutoffUnmetBuilder(qualitiesBelowCutoff, movieTags, quality, sortingByQuality), pagingSpec, PagedQuery, customSortExpression);
            pagingSpec.TotalRecords = GetPagedRecordCount(MoviesWhereCutoffUnmetBuilder(qualitiesBelowCutoff, movieTags, quality, sortingByQuality).SelectCountDistinct<Movie>(x => x.Id), pagingSpec);

            return pagingSpec;
        }

        public Movie FindByPath(string path)
        {
            return Query(x => x.Path == path).FirstOrDefault();
        }

        public Dictionary<int, string> AllMoviePaths()
        {
            using (var conn = _database.OpenConnection())
            {
                var strSql = "SELECT \"Id\" AS \"Key\", \"Path\" AS \"Value\" FROM \"Movies\"";
                return conn.Query<KeyValuePair<int, string>>(strSql).ToDictionary(x => x.Key, x => x.Value);
            }
        }

        public List<MoviePathEntry> AllMoviePathEntries()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<MoviePathEntry>(
                    "SELECT \"Movies\".\"Id\", \"Movies\".\"Path\", \"MovieMetadata\".\"ItemType\" " +
                    "FROM \"Movies\" JOIN \"MovieMetadata\" ON \"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\"").ToList();
            }
        }

        public List<MoviePathEntry> NonScenePathEntries()
        {
            // IN rather than NOT IN so the ItemType index is used. Written out because Dapper only expands IN @list on SQLite, not Postgres.
            var itemTypes = string.Join(", ", Enum.GetValues<ItemType>().Where(t => !t.UsesSceneLayout()).Select(t => (int)t));

            using (var conn = _database.OpenConnection())
            {
                return conn.Query<MoviePathEntry>(
                    "SELECT \"Movies\".\"Id\", \"Movies\".\"Path\", \"MovieMetadata\".\"ItemType\" " +
                    "FROM \"Movies\" JOIN \"MovieMetadata\" ON \"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\" " +
                    $"WHERE \"MovieMetadata\".\"ItemType\" IN ({itemTypes})").ToList();
            }
        }

        public List<int> AllMovieIds()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<int>("SELECT \"Id\" FROM \"Movies\" ").ToList();
            }
        }

        public List<int> AllMovieIdsAddedSince(DateTime since)
        {
            var sql = new SqlBuilder(_database.DatabaseType)
                .Select("\"Movies\".\"Id\"")
                .Where<Movie>(x => x.Added >= since)
                .AddSelectTemplate(typeof(Movie));

            using (var conn = _database.OpenConnection())
            {
                return conn.Query<int>(sql.RawSql, sql.Parameters).ToList();
            }
        }

        public List<int> AllMovieIdsOrderByLastInfoSync()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<int>("SELECT \"Movies\".\"Id\" FROM \"Movies\" JOIN \"MovieMetadata\" ON \"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\" ORDER BY \"MovieMetadata\".\"LastInfoSync\" ASC").ToList();
            }
        }

        public List<int> AllMovieTmdbIds()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<int>("SELECT \"TmdbId\" FROM \"MovieMetadata\" JOIN \"Movies\" ON (\"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\") WHERE \"TmdbId\" IS NOT NULL").ToList();
            }
        }

        public List<string> AllMovieTpdbIds()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<string>("SELECT \"TpdbId\" FROM \"MovieMetadata\" JOIN \"Movies\" ON (\"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\") WHERE \"TpdbId\" IS NOT NULL").ToList();
            }
        }

        public List<string> AllMovieStashIds()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<string>("SELECT \"StashId\" FROM \"MovieMetadata\" JOIN \"Movies\" ON (\"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\") WHERE \"StashId\" IS NOT NULL").ToList();
            }
        }

        public List<string> AllSceneForeignIds()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<string>(
                    "SELECT \"MovieMetadata\".\"ForeignId\" FROM \"MovieMetadata\" JOIN \"Movies\" ON (\"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\") WHERE \"MovieMetadata\".\"ItemType\" IN (@Scene, @Jav)",
                    new { Scene = (int)ItemType.Scene, Jav = (int)ItemType.Jav }).ToList();
            }
        }

        public List<string> FindSceneForeignIds(List<string> foreignIds)
        {
            if (foreignIds.Count == 0)
            {
                return new List<string>();
            }

            // ItemType is filtered here, not in SQL: with it in the WHERE, SQLite picks the ItemType index and
            // reads every scene (~6.5s on 450k scenes) instead of looking up the ids by the ForeignId index (~0.1s).
            var sql = new SqlBuilder(_database.DatabaseType)
                .Select("\"MovieMetadata\".\"ForeignId\", \"MovieMetadata\".\"ItemType\"")
                .Join<Movie, MovieMetadata>((m, mm) => m.MovieMetadataId == mm.Id)
                .Where<MovieMetadata>(x => foreignIds.Contains(x.ForeignId))
                .AddSelectTemplate(typeof(Movie));

            using (var conn = _database.OpenConnection())
            {
                return conn.Query<(string ForeignId, ItemType ItemType)>(sql.RawSql, sql.Parameters)
                    .Where(r => r.ItemType is ItemType.Scene or ItemType.Jav)
                    .Select(r => r.ForeignId)
                    .ToList();
            }
        }

        public List<string> AllMovieForeignIds()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<string>("SELECT \"ForeignId\" FROM \"MovieMetadata\" JOIN \"Movies\" ON (\"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\")").ToList();
            }
        }

        public Dictionary<int, List<int>> AllMovieTags()
        {
            using (var conn = _database.OpenConnection())
            {
                var strSql = "SELECT \"Id\" AS \"Key\", \"Tags\" AS \"Value\" FROM \"Movies\" WHERE \"Tags\" IS NOT NULL";
                return conn.Query<KeyValuePair<int, List<int>>>(strSql).ToDictionary(x => x.Key, x => x.Value);
            }
        }

        public List<int> GetRecommendations()
        {
            var recommendations = new List<int>();

            if (_database.DatabaseType == DatabaseType.SQLite && _database.Version < new Version("3.9.0"))
            {
                return recommendations;
            }

            using (var conn = _database.OpenConnection())
            {
                if (_database.DatabaseType == DatabaseType.PostgreSQL)
                {
                    recommendations = conn.Query<int>(@"SELECT DISTINCT ""Rec"" FROM (
                                                    SELECT DISTINCT ""Rec"" FROM
                                                    (
                                                    SELECT DISTINCT CAST(""value"" AS INT) AS ""Rec"" FROM ""MovieMetadata"" JOIN ""Movies"" ON ""Movies"".""MovieMetadataId"" = ""MovieMetadata"".""Id"", json_array_elements_text((""MovieMetadata"".""Recommendations"")::json)
                                                    WHERE CAST(""value"" AS INT) NOT IN (SELECT ""TmdbId"" FROM ""MovieMetadata"" union SELECT ""TmdbId"" from ""ImportExclusions"" as sub1) LIMIT 10
                                                    ) as sub2
                                                    UNION
                                                    SELECT ""Rec"" FROM
                                                    (
                                                    SELECT CAST(""value"" AS INT) AS ""Rec"" FROM ""MovieMetadata"" JOIN ""Movies"" ON ""Movies"".""MovieMetadataId"" = ""MovieMetadata"".""Id"", json_array_elements_text((""MovieMetadata"".""Recommendations"")::json)
                                                    WHERE CAST(""value"" AS INT) NOT IN (SELECT ""TmdbId"" FROM ""MovieMetadata"" union SELECT ""TmdbId"" from ""ImportExclusions"" as sub2)
                                                    GROUP BY ""Rec"" ORDER BY count(*) DESC LIMIT 120
                                                    ) as sub4
                                                    ) as sub5
                                                    LIMIT 100;").ToList();
                }
                else
                {
                    recommendations = conn.Query<int>(@"SELECT DISTINCT ""Rec"" FROM (
                                                    SELECT DISTINCT ""Rec"" FROM
                                                    (
                                                    SELECT DISTINCT CAST(""j"".""value"" AS INT) AS ""Rec"" FROM ""MovieMetadata"" JOIN ""Movies"" ON ""Movies"".""MovieMetadataId"" == ""MovieMetadata"".""Id""
                                                    CROSS JOIN json_each(""MovieMetadata"".""Recommendations"") AS ""j""
                                                    WHERE ""Rec"" NOT IN (SELECT ""TmdbId"" FROM ""MovieMetadata"" union SELECT ""TmdbId"" from ""ImportExclusions"") LIMIT 10
                                                    )
                                                    UNION
                                                    SELECT ""Rec"" FROM
                                                    (
                                                    SELECT CAST(""j"".""value"" AS INT) AS ""Rec"" FROM ""MovieMetadata"" JOIN ""Movies"" ON ""Movies"".""MovieMetadataId"" == ""MovieMetadata"".""Id""
                                                    CROSS JOIN json_each(""MovieMetadata"".""Recommendations"") AS ""j""
                                                    WHERE ""Rec"" NOT IN (SELECT ""TmdbId"" FROM ""MovieMetadata"" union SELECT ""TmdbId"" from ""ImportExclusions"")
                                                    GROUP BY ""Rec"" ORDER BY count(*) DESC LIMIT 120
                                                    )
                                                    )
                                                    LIMIT 100;").ToList();
                }
            }

            return recommendations;
        }

        public bool ExistsByMetadataId(int metadataId)
        {
            return Query(x => x.MovieMetadataId == metadataId).Any();
        }

        public HashSet<int> AllMovieWithCollectionsTmdbIds()
        {
            using (var conn = _database.OpenConnection())
            {
                return conn.Query<int>("SELECT \"TmdbId\" FROM \"MovieMetadata\" JOIN \"Movies\" ON (\"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\") WHERE \"CollectionTmdbId\" > 0").ToHashSet();
            }
        }

        public void SetFileId(List<Movie> movies)
        {
            SetFields(movies, m => m.MovieFileId);
        }

        public void SavePossibleDuplicates(IList<Movie> movies)
        {
            SetFieldsWithoutEvents(movies, m => m.PossibleDuplicates, m => m.PossibleDuplicatesCheckedAt);
        }

        public List<Movie> GetMoviesNeedingPossibleDuplicatesCheck(DateTime staleBefore, int limit)
        {
            return Query(Builder()
                .Where<Movie>(m => m.MovieFileId == 0 &&
                                   m.Monitored &&
                                   (m.PossibleDuplicatesCheckedAt == null || m.PossibleDuplicatesCheckedAt < staleBefore))
                .OrderBy($"\"Movies\".\"Id\" ASC LIMIT {limit}"));
        }

        public List<int> FindMissingMovieIdsWithPossibleDuplicate(int? movieFileId, int? libraryMovieId)
        {
            if (!movieFileId.HasValue && !libraryMovieId.HasValue)
            {
                return new List<int>();
            }

            var isPostgres = _database.DatabaseType == DatabaseType.PostgreSQL;
            var sql = (isPostgres, movieFileId.HasValue, libraryMovieId.HasValue) switch
            {
                (true, true, true) => PostgresFileAndLibraryCandidatesSql,
                (true, true, false) => PostgresFileCandidatesSql,
                (true, false, true) => PostgresLibraryCandidatesSql,
                (false, true, true) => SqliteFileAndLibraryCandidatesSql,
                (false, true, false) => SqliteFileCandidatesSql,
                (false, false, true) => SqliteLibraryCandidatesSql,
                _ => throw new InvalidOperationException("At least one id is required")
            };

            var parameters = new DynamicParameters();

            if (movieFileId.HasValue)
            {
                parameters.Add("MovieFileId", movieFileId.Value);
            }

            if (libraryMovieId.HasValue)
            {
                parameters.Add("LibraryMovieId", libraryMovieId.Value);
            }

            using var conn = _database.OpenConnection();

            return conn.Query<int>(sql, parameters).ToList();
        }

        public List<int> FindMissingMovieIdsBySceneIds(IReadOnlyCollection<string> sceneIds)
        {
            if (sceneIds.Count == 0)
            {
                return new List<int>();
            }

            var sql = _database.DatabaseType == DatabaseType.PostgreSQL ? PostgresSceneIdsSql : SqliteSceneIdsSql;
            var parameters = new DynamicParameters();
            parameters.Add("SceneIds", JsonSerializer.Serialize(sceneIds.Select(s => s.ToLowerInvariant()).ToList()));

            using var conn = _database.OpenConnection();

            return conn.Query<int>(sql, parameters).ToList();
        }

        public void ClearPossibleDuplicatesCheckedAt(IReadOnlyCollection<int> movieIds)
        {
            if (movieIds.Count == 0)
            {
                return;
            }

            var sql = _database.DatabaseType == DatabaseType.PostgreSQL ? PostgresClearPossibleDuplicatesSql : SqliteClearPossibleDuplicatesSql;
            var parameters = new DynamicParameters();
            parameters.Add("Ids", JsonSerializer.Serialize(movieIds.ToList()));

            using var conn = _database.OpenConnection();

            conn.Execute(sql, parameters);
        }

        public List<Movie> SearchMovies(string cleanTitle, string foreignId)
        {
            var movieDictionary = new Dictionary<int, Movie>();

            var builder = new SqlBuilder(_database.DatabaseType)
                .Join<Movie, QualityProfile>((m, p) => m.QualityProfileId == p.Id)
                .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
                .LeftJoin<MovieMetadata, AlternativeTitle>((mm, t) => mm.Id == t.MovieMetadataId)
                .LeftJoin<Movie, MovieFile>((m, f) => m.Id == f.MovieId)
                .Where<MovieMetadata>(x => x.CleanTitle.Contains(cleanTitle) || x.ForeignId == foreignId);

            _ = _database.QueryJoined<Movie, MovieMetadata, QualityProfile, MovieFile, AlternativeTitle>(
                builder,
                (movie, metadata, qualityProfile, file, altTitle) => Map(movieDictionary, movie, metadata, qualityProfile, file, altTitle));
            return movieDictionary.Values.ToList();
        }

        // Library search ranks every match before it pages, so this reads only the columns the
        // ranking needs. The page is then loaded in full by id.
        // foreignId is the raw query. A JAV code such as GAR-204 is also matched as a prefix, ignoring case and
        // separators, so GAR204, gar 204 and GAR all find it while 204 alone does not.
        public List<MovieTitleMatch> SearchMovieTitles(string cleanTitle, string foreignId)
        {
            var normalizedCode = JavCode.Normalize(foreignId);

            using var conn = _database.OpenConnection();

            // An empty normalized query would turn the code clause into LIKE '%' and match every coded row
            return conn.Query<MovieTitleMatch>(
                normalizedCode.IsNullOrWhiteSpace() ? SearchTitlesSql : SearchTitlesOrCodeSql,
                new { Pattern = $"%{cleanTitle}%", ForeignId = foreignId, CodePrefix = normalizedCode + "%" }).ToList();
        }

        // Dateless release matching compares titles across a whole studio, which can be 20k+ scenes, so it reads
        // only the title columns. The few titles that can match are then loaded in full by id. Movies of the
        // studio are included, as they were when the whole studio was loaded.
        public List<MovieTitleMatch> GetStudioTitles(string studioForeignId)
        {
            using var conn = _database.OpenConnection();

            return conn.Query<MovieTitleMatch>(
                "SELECT \"Movies\".\"Id\", \"MovieMetadata\".\"Title\", \"MovieMetadata\".\"ForeignId\" " +
                "FROM \"Movies\" JOIN \"MovieMetadata\" ON \"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\" " +
                "WHERE \"MovieMetadata\".\"StudioForeignId\" = @StudioForeignId",
                new { StudioForeignId = studioForeignId }).ToList();
        }

        // A release that leads with the studio name keeps the movie's title at the end of its own
        // (whisparr/whisparr-next#181), so the last word of the release title is also the last word
        // of the movie's. Narrow to the rows whose clean title ends with it - a necessary condition
        // for a whole-word suffix match - reading only the title columns like GetStudioTitles. The
        // rows that survive are validated in C# and loaded in full by id. An empty clean title
        // would turn the LIKE into '%' and match every row.
        public List<MovieTitleMatch> GetMovieTitlesEndingWith(string lastWord)
        {
            using var conn = _database.OpenConnection();

            return conn.Query<MovieTitleMatch>(
                "SELECT \"Movies\".\"Id\", \"MovieMetadata\".\"Title\", \"MovieMetadata\".\"CleanTitle\", \"MovieMetadata\".\"ItemType\", \"MovieMetadata\".\"ForeignId\", \"MovieMetadata\".\"Code\" " +
                "FROM \"Movies\" JOIN \"MovieMetadata\" ON \"Movies\".\"MovieMetadataId\" = \"MovieMetadata\".\"Id\" " +
                "WHERE \"MovieMetadata\".\"CleanTitle\" <> '' AND \"MovieMetadata\".\"CleanTitle\" LIKE @Pattern",
                new { Pattern = "%" + lastWord }).ToList();
        }

        // Unlike Get(ids), leaves out ids deleted since they were read instead of throwing
        public List<Movie> GetExisting(List<int> ids)
        {
            return ids.Any() ? Query(m => ids.Contains(m.Id)) : new List<Movie>();
        }

        // Keyset page over the Movies primary key. Reading only IDs first keeps the
        // MovieMetadata TOAST columns out of the scan and lets the cursor advance past
        // orphaned rows; hydration then uses Builder() so the page carries the same
        // alternative titles and media info as exact-id lookups.
        public MovieKeysetPage GetMoviesAfterId(int afterId, int limit)
        {
            List<int> ids;
            using (var conn = _database.OpenConnection())
            {
                ids = conn.Query<int>(
                    "SELECT \"Id\" FROM \"Movies\" WHERE \"Id\" > @AfterId ORDER BY \"Id\" LIMIT @Limit",
                    new { AfterId = afterId, Limit = limit + 1 }).ToList();
            }

            var hasMore = ids.Count > limit;
            if (hasMore)
            {
                ids.RemoveAt(limit);
            }

            var result = new MovieKeysetPage
            {
                NextCursorId = hasMore && ids.Count > 0 ? ids[^1] : null
            };

            if (ids.Count == 0)
            {
                return result;
            }

            var byId = Query(Builder().Where<Movie>(m => ids.Contains(m.Id))).ToDictionary(m => m.Id);
            result.Movies = ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();

            return result;
        }

        protected override SqlBuilder Builder() => new SqlBuilder(_database.DatabaseType)
            .Join<Movie, QualityProfile>((m, p) => m.QualityProfileId == p.Id)
            .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
            .LeftJoin<Movie, MovieFile>((m, f) => m.Id == f.MovieId)
            .LeftJoin<MovieMetadata, AlternativeTitle>((mm, t) => mm.Id == t.MovieMetadataId);

        protected override List<Movie> Query(SqlBuilder builder)
        {
            var movieDictionary = new Dictionary<int, Movie>();

            _ = _database.QueryJoined<Movie, MovieMetadata, QualityProfile, MovieFile, AlternativeTitle>(
                builder,
                (movie, metadata, qualityProfile, file, altTitle) => Map(movieDictionary, movie, metadata, qualityProfile, file, altTitle));

            return movieDictionary.Values.ToList();
        }

        protected override IEnumerable<Movie> PagedQuery(SqlBuilder sql) =>
            _database.QueryJoined<Movie, MovieMetadata>(sql, (movie, movieMetadata) =>
            {
                movie.MovieMetadata = movieMetadata;
                return movie;
            });

        // Paged queries omit the AlternativeTitles JOIN to prevent duplicate rows.
        // The one-to-many JOIN in Builder() multiplies rows; PagedQuery maps each
        // SQL row directly without the deduplication that Query() performs via Map().
        // QualityProfile is intentionally not joined: QualityProfileId on Movies is sufficient
        // for sort/filter, and GetPaged hydrates the profile itself from the profile repository.
        protected override SqlBuilder PagedBuilder() => new SqlBuilder(_database.DatabaseType)
            .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
            .LeftJoin<Movie, MovieFile>((m, f) => m.MovieFileId == f.Id);

        private static string BuildPagedMovieFileColumns()
        {
            var table = TableMapping.Mapper.TableNameMapping(typeof(MovieFile));
            var excluded = TableMapping.Mapper.ExcludeProperties(typeof(MovieFile)).Select(x => x.Name).ToList();

            var columns = typeof(MovieFile).GetProperties()
                .Where(x => x.IsMappableProperty() &&
                            !excluded.Contains(x.Name) &&
                            x.Name != nameof(MovieFile.MediaInfo) &&
                            x.Name != nameof(MovieFile.FingerprintCandidates) &&
                            x.Name != nameof(MovieFile.FingerprintCandidatesCheckedAt))
                .Select(x => x.Name)

                // Dapper splits on the first "Id" column, so the file's must lead its segment.
                .OrderBy(x => x == nameof(ModelBase.Id) ? 0 : 1)
                .ThenBy(x => x, StringComparer.Ordinal)
                .Select(x => $"\"{table}\".\"{x}\"");

            return string.Join(", ", columns);
        }

        private static Movie Map(Dictionary<int, Movie> dict, Movie movie, MovieMetadata metadata, QualityProfile qualityProfile, MovieFile movieFile, AlternativeTitle altTitle = null)
        {
            if (!dict.TryGetValue(movie.Id, out var movieEntry))
            {
                movieEntry = movie;
                movieEntry.MovieMetadata = metadata;
                movieEntry.QualityProfile = qualityProfile;
                movieEntry.MovieFile = movieFile;
                dict.Add(movieEntry.Id, movieEntry);
            }

            if (altTitle != null)
            {
                movieEntry.MovieMetadata.Value.AlternativeTitles.Add(altTitle);
            }

            return movieEntry;
        }

        // Matches BuildQualityCutoffWhereClause: the quality column holds a serialised
        // revision object, so the id is matched inside the JSON text.
        private static string BuildQualityFilterWhereClause(List<int> qualityIds)
        {
            var clauses = qualityIds
                .Select(id => string.Format("\"MovieFiles\".\"Quality\" LIKE '%_quality_: {0},%'", id))
                .ToList();

            return string.Format("({0})", string.Join(" OR ", clauses));
        }

        // Phase 1 of GetPaged: same filters/sort/page, but SELECTs only Movies.Id so the
        // sort never touches TOAST. The template mirrors SelectTemplate plus /**orderby**/
        // because GetPagedRecords appends the ORDER BY/LIMIT/OFFSET before calling back.
        private IEnumerable<Movie> PagedIdsQuery(SqlBuilder builder)
        {
            var sql = builder
                .Select($"\"{_table}\".\"Id\"")
                .AddTemplate("SELECT /**select**/ FROM \"Movies\" /**join**/ /**innerjoin**/ /**leftjoin**/ /**where**/ /**groupby**/ /**having**/ /**orderby**/");

            using var conn = _database.OpenConnection();

            return conn.Query<int>(sql.RawSql, sql.Parameters)
                .Select(id => new Movie { Id = id })
                .ToList();
        }

        private List<Movie> HydratePagedPage(List<int> ids)
        {
            var builder = PagedBuilder().Where<Movie>(m => ids.Contains(m.Id));
            var movies = PagedQueryWithFile(builder).ToList();
            var byId = movies.ToDictionary(m => m.Id);

            return ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        }

        // The index renders the file's quality, so the paged index needs MovieFile hydrated.
        // MoviesWithoutFiles and MoviesWhereCutoffUnmet deliberately keep using PagedQuery: they
        // GROUP BY Movies.Id, and selecting a non-aggregated file column under that errors on
        // Postgres. QualityProfile comes from the repository rather than a JOIN because
        // MovieFileResource.ToResource dereferences it to compute QualityCutoffNotMet.
        private IEnumerable<Movie> PagedQueryWithFile(SqlBuilder builder)
        {
            var profiles = _profileRepository.All().ToDictionary(x => x.Id);

            // A movie can point at a profile that no longer exists, and QualityCutoffNotMet
            // dereferences the profile, so fall back the way All() does rather than leave it null.
            var fallbackProfile = profiles.Values.FirstOrDefault(x => x.Fallback) ?? profiles.Values.FirstOrDefault();

            var sql = builder
                .Select($"\"{_table}\".*, \"MovieMetadata\".*, {_pagedMovieFileColumns}")
                .AddSelectTemplate(typeof(Movie));

            return _database.Query<Movie, MovieMetadata, MovieFile, Movie>(
                sql.RawSql,
                (movie, movieMetadata, movieFile) =>
                {
                    movie.MovieMetadata = movieMetadata;
                    movie.MovieFile = movieFile;
                    movie.QualityProfile = profiles.TryGetValue(movie.QualityProfileId, out var profile) ? profile : fallbackProfile;

                    return movie;
                },
                sql.Parameters);
        }

        private string BuildQualityCutoffWhereClause(List<QualitiesBelowCutoff> qualitiesBelowCutoff)
        {
            var clauses = new List<string>();

            foreach (var profile in qualitiesBelowCutoff)
            {
                foreach (var belowCutoff in profile.QualityIds)
                {
                    clauses.Add(string.Format($"(\"{_table}\".\"QualityProfileId\" = {profile.ProfileId} AND \"MovieFiles\".\"Quality\" LIKE '%_quality_: {belowCutoff},%')"));
                }
            }

            return string.Format("({0})", string.Join(" OR ", clauses));
        }

        // Tags live as a JSON array on the Movies row rather than in a join table,
        // so membership has to be tested by expanding the array in SQL. The two
        // engines spell that differently.
        private string BuildMovieTagsWhereClause(HashSet<int> tagIds)
        {
            var ids = string.Join(",", tagIds);

            if (_database.DatabaseType == DatabaseType.PostgreSQL)
            {
                return string.Format(
                    "EXISTS (SELECT 1 FROM jsonb_array_elements_text(\"{0}\".\"Tags\"::jsonb) AS elem WHERE elem::int IN ({1}))",
                    _table,
                    ids);
            }

            return string.Format(
                "EXISTS (SELECT 1 FROM json_each(\"{0}\".\"Tags\") WHERE json_each.value IN ({1}))",
                _table,
                ids);
        }

        // This is a bit of a hack, but if you try to combine / rationalise these then
        // SQLite makes a mess of the query plan and ends up doing a table scan
        private List<Movie> FindByMovieTitles(List<string> titles)
        {
            var movieDictionary = new Dictionary<int, Movie>();

            var builder = new SqlBuilder(_database.DatabaseType)
                .Join<Movie, QualityProfile>((m, p) => m.QualityProfileId == p.Id)
                .Join<Movie, MovieMetadata>((m, p) => m.MovieMetadataId == p.Id)
                .LeftJoin<Movie, MovieFile>((m, f) => m.Id == f.MovieId)
                .Where<MovieMetadata>(x => titles.Contains(x.CleanTitle));

            _ = _database.QueryJoined<Movie, MovieMetadata, QualityProfile, MovieFile>(
                builder,
                (movie, metadata, qualityProfile, file) => Map(movieDictionary, movie, metadata, qualityProfile, file));

            return movieDictionary.Values.ToList();
        }

        private List<Movie> FindByAltTitles(List<string> titles)
        {
            var movieDictionary = new Dictionary<int, Movie>();

            var builder = new SqlBuilder(_database.DatabaseType)
                .Join<AlternativeTitle, MovieMetadata>((t, mm) => t.MovieMetadataId == mm.Id)
                .Join<MovieMetadata, Movie>((mm, m) => mm.Id == m.MovieMetadataId)
                .Join<Movie, QualityProfile>((m, p) => m.QualityProfileId == p.Id)
                .LeftJoin<Movie, MovieFile>((m, f) => m.Id == f.MovieId)
                .Where<AlternativeTitle>(x => titles.Contains(x.CleanTitle));

            _ = _database.QueryJoined<AlternativeTitle, QualityProfile, Movie, MovieMetadata, MovieFile>(
                builder,
                (altTitle, qualityProfile, movie, metadata, file) =>
                {
                    _ = Map(movieDictionary, movie, metadata, qualityProfile, file, altTitle);
                    return null;
                });

            return movieDictionary.Values.ToList();
        }
    }
}
