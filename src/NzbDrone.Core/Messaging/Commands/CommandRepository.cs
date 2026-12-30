using System;
using System.Collections.Generic;
using System.Linq;
using Dapper;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Messaging.Commands
{
    public interface ICommandRepository : IBasicRepository<CommandModel>
    {
        void Trim();
        void OrphanStarted();
        List<CommandModel> Queued();
        void Start(CommandModel command);
        void End(CommandModel command);
    }

    public class CommandRepository : BasicRepository<CommandModel>, ICommandRepository
    {
        private readonly IManualImportOutcomeRepository _outcomeRepository;

        public CommandRepository(IMainDatabase database, IEventAggregator eventAggregator, IManualImportOutcomeRepository outcomeRepository)
            : base(database, eventAggregator)
        {
            _outcomeRepository = outcomeRepository;
        }

        public void Trim()
        {
            var date = DateTime.UtcNow.AddDays(-1);
            var trimmedIds = Query(c => c.EndedAt < date).Select(c => c.Id).ToList();

            _outcomeRepository.DeleteForCommands(trimmedIds);

            Delete(c => c.EndedAt < date);
        }

        public void OrphanStarted()
        {
            var sql = @"UPDATE ""Commands"" SET ""Status"" = @Orphaned, ""EndedAt"" = @Ended WHERE ""Status"" = @Started";
            var args = new
                {
                    Orphaned = (int)CommandStatus.Orphaned,
                    Started = (int)CommandStatus.Started,
                    Ended = DateTime.UtcNow
                };

            using (var conn = _database.OpenConnection())
            {
                conn.Execute(sql, args);
            }
        }

        public List<CommandModel> Queued()
        {
            return Query(x => x.Status == CommandStatus.Queued);
        }

        public void Start(CommandModel command)
        {
            SetFields(command, c => c.StartedAt, c => c.Status);
        }

        public void End(CommandModel command)
        {
            SetFields(command, c => c.EndedAt, c => c.Status, c => c.Duration, c => c.Exception);
        }
    }
}
