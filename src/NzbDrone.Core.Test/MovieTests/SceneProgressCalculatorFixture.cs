using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Movies;

namespace NzbDrone.Core.Test.MovieTests
{
    [TestFixture]
    public class SceneProgressCalculatorFixture
    {
        [Test]
        public void Calculate_returns_percentage()
        {
            SceneProgressCalculator.Calculate(1, 2).Should().Be(50);
        }

        [Test]
        public void Calculate_returns_100_when_no_scenes_are_monitored_or_downloaded()
        {
            SceneProgressCalculator.Calculate(0, 0).Should().Be(100);
        }

        [Test]
        public void Calculate_returns_100_when_complete()
        {
            SceneProgressCalculator.Calculate(3, 3).Should().Be(100);
        }
    }
}
