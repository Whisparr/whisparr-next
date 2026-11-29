using NUnit.Framework;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class CommandCancellationServiceFixture
    {
        private CommandCancellationService _subject;

        [SetUp]
        public void Setup()
        {
            _subject = new CommandCancellationService();
        }

        [Test]
        public void cancel_unknown_command_should_return_false()
        {
            Assert.That(_subject.Cancel(1), Is.False);
        }

        [Test]
        public void cancel_registered_command_should_cancel_token()
        {
            var token = _subject.Register(1);

            Assert.That(_subject.Cancel(1), Is.True);
            Assert.That(token.IsCancellationRequested, Is.True);
        }

        [Test]
        public void complete_should_remove_registration()
        {
            _subject.Register(1);
            _subject.Complete(1);

            Assert.That(_subject.Cancel(1), Is.False);
        }

        [Test]
        public void register_twice_should_cancel_previous_token()
        {
            var first = _subject.Register(1);
            var second = _subject.Register(1);

            Assert.That(first.IsCancellationRequested, Is.True);
            Assert.That(second.IsCancellationRequested, Is.False);

            _subject.Complete(1);
        }
    }
}
