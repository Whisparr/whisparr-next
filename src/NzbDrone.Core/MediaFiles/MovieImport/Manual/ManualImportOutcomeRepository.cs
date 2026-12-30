using System.Collections.Generic;
using System.Linq;
using Dapper;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public interface IManualImportOutcomeRepository : IBasicRepository<ManualImportOutcome>
    {
        List<ManualImportOutcome> GetByCommandId(int commandId);
        void Save(ManualImportOutcome outcome);
        void DeleteForCommands(IEnumerable<int> commandIds);
    }

    public class ManualImportOutcomeRepository : BasicRepository<ManualImportOutcome>, IManualImportOutcomeRepository
    {
        public ManualImportOutcomeRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<ManualImportOutcome> GetByCommandId(int commandId)
        {
            return Query(o => o.CommandId == commandId).ToList();
        }

        public void Save(ManualImportOutcome outcome)
        {
            var existing = Query(o => o.CommandId == outcome.CommandId && o.Path == outcome.Path).SingleOrDefault();

            if (existing == null)
            {
                Insert(outcome);
            }
            else
            {
                outcome.Id = existing.Id;
                Update(outcome);
            }
        }

        public void DeleteForCommands(IEnumerable<int> commandIds)
        {
            var ids = commandIds.ToList();

            if (ids.Count == 0)
            {
                return;
            }

            using (var conn = _database.OpenConnection())
            {
                // _table comes from TableMapping, not user input; CommandId is bound as a parameter.
#pragma warning disable S2077
                conn.Execute($"DELETE FROM \"{_table}\" WHERE \"CommandId\" = @CommandId", ids.Select(id => new { CommandId = id }));
#pragma warning restore S2077
            }
        }
    }
}
