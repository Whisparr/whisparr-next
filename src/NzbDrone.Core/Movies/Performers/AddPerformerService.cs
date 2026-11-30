using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.EnsureThat;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies.Performers.Commands;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.Movies.Performers
{
    public interface IAddPerformerService
    {
        Performer AddPerformer(Performer newPerformer, bool ignoreErrors = false);
        List<Performer> AddPerformers(List<Performer> newPerformers, bool ignoreErrors = false);
    }

    public class AddPerformerService : IAddPerformerService
    {
        // A missing performer is credited on many scenes; without this, every scene's refresh asks again.
        private static readonly TimeSpan MissingPerformerLifetime = TimeSpan.FromHours(24);

        private readonly IPerformerService _performerService;
        private readonly IProvideMovieInfo _performerInfo;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IMetadataSourceService _metadataSourceService;
        private readonly IConfigService _configService;
        private readonly ICached<bool> _missingPerformers;
        private readonly Logger _logger;

        public AddPerformerService(IPerformerService performerService,
                                   IProvideMovieInfo performerInfo,
                                   IManageCommandQueue commandQueueManager,
                                   IMetadataSourceService metadataSourceService,
                                   IConfigService configService,
                                   ICacheManager cacheManager,
                                   Logger logger)
        {
            _metadataSourceService = metadataSourceService;
            _configService = configService;
            _missingPerformers = cacheManager.GetCache<bool>(GetType(), "missingPerformers");
            _performerService = performerService;
            _performerInfo = performerInfo;
            _commandQueueManager = commandQueueManager;
            _logger = logger;
        }

        public Performer AddPerformer(Performer newPerformer, bool ignoreErrors = false)
        {
            Ensure.That(newPerformer, () => newPerformer).IsNotNull();

            _metadataSourceService.EnsureLocked();

            var existingPerformer = _performerService.FindByForeignId(newPerformer.ForeignId);

            if (existingPerformer is { Visibility: PerformerVisibility.Hidden })
            {
                return ShowHiddenPerformer(existingPerformer, newPerformer);
            }

            newPerformer = AddSkyhookData(newPerformer);
            newPerformer = SetPropertiesAndValidate(newPerformer);

            _logger.Info("Adding Performer {0}", newPerformer.Name);

            try
            {
                _performerService.AddPerformer(newPerformer);
            }
            catch (Exception ex)
            {
                if (!ignoreErrors)
                {
                    throw;
                }

                _logger.Debug(ex, "Performer {0} was not added due to an exception. {1}", newPerformer.ForeignId, ex.Message);
            }

            return newPerformer;
        }

        public List<Performer> AddPerformers(List<Performer> newPerformers, bool ignoreErrors = false)
        {
            _metadataSourceService.EnsureLocked();

            var added = DateTime.UtcNow;
            var performersToAdd = new List<Performer>();

            // Runs once per scene during a refresh, so it can't load every performer in the library.
            var existingPerformerForeignIds = _performerService.FindByForeignIds(newPerformers.Select(p => p.ForeignId).Distinct().ToList())
                                                               .Select(p => p.ForeignId)
                                                               .ToHashSet();

            foreach (var m in newPerformers)
            {
                try
                {
                    if (existingPerformerForeignIds.Contains(m.ForeignId))
                    {
                        _logger.Debug("Foreign ID {0} was not added due to validation failure: Performer already exists in database", m.ForeignId);
                        continue;
                    }

                    if (performersToAdd.Any(f => f.ForeignId == m.ForeignId))
                    {
                        _logger.Debug("Foreign ID {0} was not added due to validation failure: Performer already exists on list", m.ForeignId);
                        continue;
                    }

                    // Already warned about when first found missing
                    if (ignoreErrors && _missingPerformers.Find(m.ForeignId))
                    {
                        _logger.Debug("Performer {0} was not added: not found in the metadata source", m.ForeignId);
                        continue;
                    }

                    var performer = AddSkyhookData(m);
                    performer = SetPropertiesAndValidate(performer);

                    performer.Added = added;

                    _logger.Info("Adding Performer {0}", performer.Name);

                    performersToAdd.Add(performer);
                }
                catch (ValidationException ex)
                {
                    if (!ignoreErrors)
                    {
                        throw;
                    }

                    // Batches are a scene's credits: one missing performer skips that credit, not the scene.
                    _logger.Warn(ex, "Performer {0} was not added due to validation failures. {1}", m.ForeignId, ex.Message);
                }
                catch (Exception ex)
                {
                    if (!ignoreErrors)
                    {
                        throw;
                    }

                    _logger.Warn(ex, "Performer {0} was not added due to an exception. {1}", m.ForeignId, ex.Message);
                }
            }

            return _performerService.AddPerformers(performersToAdd);
        }

        // A hidden performer is already in the database, so adding them means taking on the new settings and becoming visible
        private Performer ShowHiddenPerformer(Performer existingPerformer, Performer newPerformer)
        {
            _logger.Info("Showing hidden Performer {0}", existingPerformer.Name);

            existingPerformer.ApplyChanges(newPerformer);
            existingPerformer.Visibility = PerformerVisibility.Visible;
            ApplyDefaultDownloadCovers(existingPerformer);

            var performer = _performerService.Update(existingPerformer);

            if (performer.Monitored || performer.MoviesMonitored || performer.JavMonitored)
            {
                _commandQueueManager.Push(new RefreshPerformersCommand(new List<int> { performer.Id }));
            }

            return performer;
        }

        private Performer AddSkyhookData(Performer newPerformer)
        {
            var performer = new Performer();

            if (_missingPerformers.Find(newPerformer.ForeignId))
            {
                throw PerformerNotFound(newPerformer.ForeignId);
            }

            try
            {
                performer = _performerInfo.GetPerformerInfo(newPerformer.ForeignId);
            }
            catch (MovieNotFoundException ex)
            {
                _logger.Warn(ex, "Performer {0} was not found in the metadata source.", newPerformer.ForeignId);
                _missingPerformers.Set(newPerformer.ForeignId, true, MissingPerformerLifetime);

                throw PerformerNotFound(newPerformer.ForeignId);
            }

            performer.ApplyChanges(newPerformer);
            ApplyDefaultDownloadCovers(performer);

            return performer;
        }

        // Global defaults only ever turn covers off: an explicit false from the caller always wins.
        // Showing a hidden performer counts as adding them, so it takes the default too.
        private void ApplyDefaultDownloadCovers(Performer performer)
        {
            performer.DownloadCovers = performer.DownloadCovers && _configService.DefaultDownloadPerformerCovers;
        }

        private static ValidationException PerformerNotFound(string foreignId)
        {
            return new ValidationException(new List<ValidationFailure>
                                           {
                                               new ValidationFailure("StashId", $"A performer with this ID was not found: {foreignId}", foreignId)
                                           });
        }

        private Performer SetPropertiesAndValidate(Performer newPerformer)
        {
            newPerformer.CleanName = newPerformer.Name.CleanMovieTitle();
            newPerformer.SortName = MovieTitleNormalizer.Normalize(newPerformer.Name, newPerformer.ForeignId);
            newPerformer.Added = DateTime.UtcNow;

            return newPerformer;
        }
    }
}
