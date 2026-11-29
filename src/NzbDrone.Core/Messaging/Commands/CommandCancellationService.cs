using System;
using System.Collections.Concurrent;
using System.Threading;

namespace NzbDrone.Core.Messaging.Commands
{
    public interface ICommandCancellationService
    {
        CancellationToken Register(int commandId);
        bool Cancel(int commandId);
        void Complete(int commandId);
    }

    public class CommandCancellationService : ICommandCancellationService
    {
        private readonly ConcurrentDictionary<int, CancellationTokenSource> _sources = new();

        public CancellationToken Register(int commandId)
        {
            var cts = new CancellationTokenSource();
            _sources.AddOrUpdate(commandId, cts, (_, existing) =>
            {
                existing.Cancel();
                existing.Dispose();

                return cts;
            });

            return cts.Token;
        }

        public bool Cancel(int commandId)
        {
            if (_sources.TryGetValue(commandId, out var cts))
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }

                return true;
            }

            return false;
        }

        public void Complete(int commandId)
        {
            if (_sources.TryRemove(commandId, out var cts))
            {
                cts.Dispose();
            }
        }
    }
}
