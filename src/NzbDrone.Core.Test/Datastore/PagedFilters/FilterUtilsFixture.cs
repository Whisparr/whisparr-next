using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.PagedFilters;

namespace NzbDrone.Core.Test.Datastore.PagedFilters
{
    [TestFixture]
    public class FilterUtilsFixture
    {
        [Test]
        public void ParseDoubleArray_parses_numbers()
        {
            var element = JsonDocument.Parse("[1, 2.5]").RootElement;
            FilterUtils.ParseDoubleArray(element).Should().Equal(1.0, 2.5);
        }

        [Test]
        public void ParseDoubleArray_parses_strings()
        {
            var element = JsonDocument.Parse("[\"3\",\"4.5\"]").RootElement;
            FilterUtils.ParseDoubleArray(element).Should().Equal(3.0, 4.5);
        }

        [Test]
        public void ParseDoubleArray_ignores_invalid_values()
        {
            var element = JsonDocument.Parse("[\"nope\", true, 2.5]").RootElement;
            FilterUtils.ParseDoubleArray(element).Should().Equal(2.5);
        }

        [Test]
        public void ParseDoubleArray_returns_empty_for_non_array()
        {
            var element = JsonDocument.Parse("5").RootElement;
            FilterUtils.ParseDoubleArray(element).Should().BeEmpty();
        }
    }
}
