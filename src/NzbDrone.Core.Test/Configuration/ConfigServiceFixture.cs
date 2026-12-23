using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Configuration
{
    [TestFixture]
    public class ConfigServiceFixture : TestBase<ConfigService>
    {
        [SetUp]
        public void SetUp()
        {
        }

        [Test]
        public void Add_new_value_to_database()
        {
            const string key = "RssSyncInterval";
            const int value = 12;

            Subject.RssSyncInterval = value;

            AssertUpsert(key, value);
        }

        [Test]
        public void Get_value_should_return_default_when_no_value()
        {
            Subject.RssSyncInterval.Should().Be(30);
        }

        [Test]
        public void get_value_with_persist_should_store_default_value()
        {
            var salt = Subject.HmacSalt;
            salt.Should().NotBeNullOrWhiteSpace();
            AssertUpsert("HmacSalt", salt);
        }

        [Test]
        public void get_value_with_out_persist_should_not_store_default_value()
        {
            var interval = Subject.RssSyncInterval;
            interval.Should().Be(30);
            Mocker.GetMock<IConfigRepository>().Verify(c => c.Insert(It.IsAny<Config>()), Times.Never());
        }

        [Test]
        public void should_default_whisparr_monitor_new_items_to_true()
        {
            Subject.WhisparrMonitorNewItems.Should().BeTrue();
        }

        [Test]
        public void should_persist_and_read_back_disabled_whisparr_monitor_new_items()
        {
            Subject.WhisparrMonitorNewItems = false;

            AssertUpsert("WhisparrMonitorNewItems", false);

            Mocker.GetMock<IConfigRepository>()
                  .Setup(c => c.All())
                  .Returns(new List<Config>
                  {
                      new Config { Id = 1, Key = "WhisparrMonitorNewItems", Value = "False" }
                  });

            Subject.WhisparrMonitorNewItems.Should().BeFalse();
        }

        [Test]
        public void should_default_runtime_limits_per_item_type()
        {
            Subject.WhisparrValidateRuntimeMovieLimit.Should().Be(10);
            Subject.WhisparrValidateRuntimeSceneLimit.Should().Be(1);
            Subject.WhisparrValidateRuntimeJavLimit.Should().Be(1);
        }

        [Test]
        public void should_seed_runtime_limits_from_the_legacy_limit()
        {
            Subject.WhisparrValidateRuntimeLimit = 15;

            Mocker.GetMock<IConfigRepository>()
                  .Setup(c => c.All())
                  .Returns(new List<Config>
                  {
                      new Config { Id = 1, Key = "WhisparrValidateRuntimeLimit", Value = "15" }
                  });

            Subject.WhisparrValidateRuntimeMovieLimit.Should().Be(15);
            Subject.WhisparrValidateRuntimeSceneLimit.Should().Be(15);
            Subject.WhisparrValidateRuntimeJavLimit.Should().Be(15);
        }

        [Test]
        public void should_not_save_source_keys_through_config_dictionary()
        {
            var dict = new Dictionary<string, object>
            {
                { "WhisparrSceneMetadataSource", "Tpdb" },
                { "whisparrmoviemetadatasource", "TPDB" },
                { "METADATASOURCESLOCKED", "True" }
            };

            Subject.SaveConfigDictionary(dict);

            foreach (var key in new[] { "whisparrscenemetadatasource", "whisparrmoviemetadatasource", "metadatasourceslocked" })
            {
                Mocker.GetMock<IConfigRepository>().Verify(c => c.Upsert(key, It.IsAny<string>()), Times.Never());
            }
        }

        [Test]
        public void should_lock_metadata_sources_together()
        {
            Subject.LockMetadataSources(SceneMetadataType.Tpdb, MovieMetadataType.TPDB);

            AssertUpsert("WhisparrSceneMetadataSource", "tpdb");
            AssertUpsert("WhisparrMovieMetadataSource", "tpdb");
            AssertUpsert("MetadataSourcesLocked", true);
        }

        private void AssertUpsert(string key, object value)
        {
            Mocker.GetMock<IConfigRepository>().Verify(c => c.Upsert(key.ToLowerInvariant(), value.ToString()));
        }

        [Test]
        [Description("This test will use reflection to ensure each config property read/writes to a unique key")]
        public void config_properties_should_write_and_read_using_same_key()
        {
            var configProvider = Subject;
            var allProperties = typeof(ConfigService).GetProperties().Where(p => p.GetSetMethod() != null).ToList();

            var keys = new List<string>();
            var values = new List<Config>();

            Mocker.GetMock<IConfigRepository>().Setup(c => c.Upsert(It.IsAny<string>(), It.IsAny<string>())).Callback<string, string>((key, value) =>
            {
                keys.Add(key);
                values.Add(new Config { Key = key, Value = value });
            });

            Mocker.GetMock<IConfigRepository>().Setup(c => c.All()).Returns(values);

            foreach (var propertyInfo in allProperties)
            {
                object value = null;

                if (propertyInfo.PropertyType == typeof(string))
                {
                    value = Guid.NewGuid().ToString();
                }
                else if (propertyInfo.PropertyType == typeof(int))
                {
                    value = DateTime.Now.Millisecond;
                }
                else if (propertyInfo.PropertyType == typeof(bool))
                {
                    value = true;
                }
                else if (propertyInfo.PropertyType.BaseType == typeof(Enum))
                {
                    value = 0;
                }

                propertyInfo.GetSetMethod().Invoke(configProvider, new[] { value });
                var returnValue = propertyInfo.GetGetMethod().Invoke(configProvider, null);

                if (propertyInfo.PropertyType.BaseType == typeof(Enum))
                {
                    returnValue = (int)returnValue;
                }

                returnValue.Should().Be(value, propertyInfo.Name);
            }

            keys.Should().OnlyHaveUniqueItems();
        }

        [Test]
        public void should_ignore_null_properties()
        {
            Mocker.GetMock<IConfigRepository>()
                  .Setup(v => v.Get("downloadedepisodesfolder"))
                  .Returns(new Config { Id = 1, Key = "DownloadedEpisodesFolder", Value = @"C:\test".AsOsAgnostic() });

            var dict = new Dictionary<string, object>();
            dict.Add("DownloadedEpisodesFolder", null);
            Subject.SaveConfigDictionary(dict);

            Mocker.GetMock<IConfigRepository>().Verify(c => c.Upsert("downloadedepisodesfolder", It.IsAny<string>()), Times.Never());
        }
    }
}
