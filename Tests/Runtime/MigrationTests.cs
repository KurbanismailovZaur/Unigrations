using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NUnit.Framework;

namespace Unigrations.Tests
{
    [Migratable(2)]
    public sealed partial class TestSave
    {
        public int coins;
        public List<int> applied = new();
        public string name = "初";

        private static JsonObject Migrate_1(JsonObject json)
        {
            json["coins"] = json["gold"]?.GetValue<int>() ?? 0;
            json.Remove("gold");
            json["applied"] = new JsonArray(1);
            return json;
        }

        private static JsonObject Migrate_2(JsonObject json)
        {
            json["applied"].AsArray().Add(2);
            return json;
        }
    }

    [Migratable(0)]
    public partial class InitialSave
    {
        public bool enabled = true;
    }

    [Migratable(1)]
    public partial class ReplacedSave
    {
        public int value;

        private static JsonObject Migrate_1(JsonObject json) =>
            new JsonObject { ["value"] = json["old"]?.GetValue<int>() ?? 0 };
    }

    [Migratable(0)]
    public partial class ConflictingSave
    {
        [JsonPropertyName("JsonVersion")]
        public int value;
    }

    [Migratable(1)]
    public partial class InvalidSave
    {
        public int value;

        private static JsonObject Migrate_1(JsonObject json)
        {
            if (json.ContainsKey("fail"))
                throw new FormatException("Invalid value");
            return null;
        }
    }

    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    [JsonSourceGenerationOptions(IncludeFields = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
    [JsonSerializable(typeof(TestSave))]
    [JsonSerializable(typeof(InitialSave))]
    [JsonSerializable(typeof(InvalidSave))]
    [JsonSerializable(typeof(ReplacedSave))]
    [JsonSerializable(typeof(ConflictingSave))]
    internal partial class TestContext : JsonSerializerContext { }

    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed class MigrationTests
    {
        private static readonly UnigrationsConverter<TestSave> Converter =
            TestSave.CreateMigrationConverter(TestContext.Default.TestSave);

        [Test]
        public void UnversionedRunsAllSteps()
        {
            var data = Converter.Deserialize("{\"gold\":42}");
            Assert.AreEqual(42, data.coins);
            CollectionAssert.AreEqual(new[] { 1, 2 }, data.applied);
            Assert.AreEqual("初", data.name);
        }

        [Test]
        public void IntermediateRunsOnlyRemainingStep()
        {
            var data = Converter.Deserialize("{\"JsonVersion\":1,\"coins\":3,\"applied\":[]}");
            Assert.AreEqual(3, data.coins);
            CollectionAssert.AreEqual(new[] { 2 }, data.applied);
        }

        [Test]
        public void RoundTripDoesNotRunStepsAgain()
        {
            var json = Converter.Serialize(new TestSave { coins = 10, name = "🌍 Привет", applied = { 7 } });
            Assert.AreEqual(2, JsonNode.Parse(json)["JsonVersion"].GetValue<int>());
            var data = Converter.Deserialize(json);
            Assert.AreEqual("🌍 Привет", data.name);
            Assert.AreEqual(10, data.coins);
            CollectionAssert.AreEqual(new[] { 7 }, data.applied);
        }

        [Test]
        public void VersionZeroIsSupported()
        {
            var converter = InitialSave.CreateMigrationConverter(TestContext.Default.InitialSave);
            Assert.IsTrue(converter.Deserialize("{}").enabled);
            Assert.AreEqual(0, JsonNode.Parse(converter.Serialize(new InitialSave()))["JsonVersion"].GetValue<int>());
        }

        [TestCase("[]")]
        [TestCase("null")]
        [TestCase("42")]
        [TestCase("{\"JsonVersion\":null}")]
        [TestCase("{\"JsonVersion\":-1}")]
        [TestCase("{\"JsonVersion\":2.5}")]
        [TestCase("{\"JsonVersion\":\"2\"}")]
        [TestCase("{\"JsonVersion\":false}")]
        public void MalformedInputIsRejected(string json) =>
            Assert.Catch<JsonException>(() => Converter.Deserialize(json));

        [TestCase("3")]
        [TestCase("4294967296")]
        public void FutureDataIsNotMigrated(string version) =>
            Assert.Throws<NotSupportedException>(() => Converter.Deserialize("{\"JsonVersion\":" + version + "}"));

        [Test]
        public void MigrationCanReplaceDocument()
        {
            var converter = ReplacedSave.CreateMigrationConverter(TestContext.Default.ReplacedSave);
            Assert.AreEqual(31, converter.Deserialize("{\"old\":31}").value);
        }

        [Test]
        public void ReservedAliasCannotSilentlyOverwriteVersion()
        {
            var converter = ConflictingSave.CreateMigrationConverter(TestContext.Default.ConflictingSave);
            Assert.Throws<JsonException>(() => converter.Serialize(new ConflictingSave()));
        }

        [Test]
        public void FutureDocumentIsUnchanged()
        {
            var json = new JsonObject { ["JsonVersion"] = 3, ["gold"] = 8 };
            Assert.Throws<NotSupportedException>(() => Converter.Deserialize(json));
            Assert.AreEqual(8, json["gold"].GetValue<int>());
            Assert.AreEqual(3, json["JsonVersion"].GetValue<int>());
        }

        [Test]
        public void ExplicitVersionZeroRunsFromFirstStep()
        {
            var json = new JsonObject { ["JsonVersion"] = 0, ["gold"] = 9 };
            var result = Converter.Deserialize(json);
            CollectionAssert.AreEqual(new[] { 1, 2 }, result.applied);
            Assert.AreEqual(9, result.coins);
        }

        [Test]
        public void NullModelCannotOverwriteSave() =>
            Assert.Throws<ArgumentNullException>(() => Converter.Serialize(null));

        [Test]
        public void NullResultIncludesStepNumber()
        {
            var converter = InvalidSave.CreateMigrationConverter(TestContext.Default.InvalidSave);
            var error = Assert.Throws<JsonException>(() => converter.Deserialize("{}"));
            StringAssert.Contains("Migrate_1", error.Message);
        }

        [Test]
        public void MigrationPreservesCause()
        {
            var converter = InvalidSave.CreateMigrationConverter(TestContext.Default.InvalidSave);
            var error = Assert.Throws<JsonException>(() => converter.Deserialize("{\"fail\":true}"));
            Assert.IsInstanceOf<FormatException>(error.InnerException);
        }

        [Test]
        public void RegisteredConverterUsesSeparateGeneratedMetadata()
        {
            var options = new JsonSerializerOptions { IncludeFields = true, Converters = { Converter } };
            var context = new TestContext(options);
            var data = JsonSerializer.Deserialize("{\"gold\":23}", context.TestSave);
            Assert.AreEqual(23, data.coins);
            var saved = JsonSerializer.Serialize(data, context.TestSave);
            Assert.AreEqual(2, JsonNode.Parse(saved)["JsonVersion"].GetValue<int>());
        }
    }
}
