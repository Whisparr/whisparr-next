using System.Linq;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.PagedFilters;

namespace NzbDrone.Core.Test.Datastore.PagedFilters
{
    [TestFixture]
    public class NumericFilterDoubleFixture
    {
        private class TestModel
        {
            public double Progress { get; set; }
        }

        private static bool Evaluate(PagingSpec<TestModel> spec, TestModel model)
        {
            return spec.FilterExpressions.All(expr => expr.Compile()(model));
        }

        private static PagingSpec<TestModel> Apply(string jsonValue, string operation)
        {
            var spec = new PagingSpec<TestModel>();
            var element = JsonDocument.Parse(jsonValue).RootElement;
            NumericFilterDouble.Apply(spec, element, operation, m => m.Progress);
            return spec;
        }

        [Test]
        public void equal_number_matches()
        {
            var spec = Apply("[50]", "equal");
            Evaluate(spec, new TestModel { Progress = 50 }).Should().BeTrue();
            Evaluate(spec, new TestModel { Progress = 51 }).Should().BeFalse();
        }

        [Test]
        public void equal_string_value_matches()
        {
            var spec = Apply("[\"50\"]", "equal");
            Evaluate(spec, new TestModel { Progress = 50 }).Should().BeTrue();
        }

        [Test]
        public void notequal_excludes()
        {
            var spec = Apply("[50]", "notequal");
            Evaluate(spec, new TestModel { Progress = 50 }).Should().BeFalse();
            Evaluate(spec, new TestModel { Progress = 51 }).Should().BeTrue();
        }

        [Test]
        public void greaterthan()
        {
            var spec = Apply("[50]", "greaterthan");
            Evaluate(spec, new TestModel { Progress = 51 }).Should().BeTrue();
            Evaluate(spec, new TestModel { Progress = 50 }).Should().BeFalse();
        }

        [Test]
        public void lessthan()
        {
            var spec = Apply("[50]", "lessthan");
            Evaluate(spec, new TestModel { Progress = 49 }).Should().BeTrue();
            Evaluate(spec, new TestModel { Progress = 50 }).Should().BeFalse();
        }

        [Test]
        public void greaterthanorequal()
        {
            var spec = Apply("[50]", "greaterthanorequal");
            Evaluate(spec, new TestModel { Progress = 50 }).Should().BeTrue();
            Evaluate(spec, new TestModel { Progress = 49 }).Should().BeFalse();
        }

        [Test]
        public void lessthanorequal()
        {
            var spec = Apply("[50]", "lessthanorequal");
            Evaluate(spec, new TestModel { Progress = 50 }).Should().BeTrue();
            Evaluate(spec, new TestModel { Progress = 51 }).Should().BeFalse();
        }

        [Test]
        public void empty_array_produces_no_expressions()
        {
            var spec = Apply("[]", "equal");
            spec.FilterExpressions.Should().BeEmpty();
        }

        [Test]
        public void unknown_operation_produces_no_expressions()
        {
            var spec = Apply("[50]", "unknown");
            spec.FilterExpressions.Should().BeEmpty();
        }
    }
}
