using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Unigrations
{
    /// <summary>
    /// Версионирует один корневой JSON-объект. Используйте фабрику CreateMigrationConverter,
    /// которую генератор добавляет модели. Метаданные модели не должны включать этот же конвертер.
    /// </summary>
    public sealed class UnigrationsConverter<T> : JsonConverter<T> where T : class
    {
        private const string VersionKey = "JsonVersion";

        private readonly JsonTypeInfo<T> _typeInfo;
        private readonly Func<int, JsonObject, JsonObject> _migrate;

        public int Version { get; }
        public override bool HandleNull => true;

        public UnigrationsConverter(JsonTypeInfo<T> typeInfo, int version, Func<int, JsonObject, JsonObject> migrate)
        {
            _typeInfo = typeInfo ?? throw new ArgumentNullException(nameof(typeInfo));
            _migrate = migrate ?? throw new ArgumentNullException(nameof(migrate));
            Version = version >= 0 ? version : throw new ArgumentOutOfRangeException(nameof(version));
        }

        /// <summary>Проверяет версию до изменения документа. Отсутствие метки означает версию 0.</summary>
        public int ReadVersion(JsonObject json)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));

            if (!json.TryGetPropertyValue(VersionKey, out var node))
                return 0;

            if (node is not JsonValue value)
                throw InvalidVersion();

            // DOM хранит тип числа, присвоенного вручную. У разобранного JSON это JsonElement.
            if (value.TryGetValue<int>(out var version))
            {
                if (version < 0)
                    throw InvalidVersion();
                if (version <= Version)
                    return version;
                throw FutureVersion(version.ToString());
            }

            if (value.TryGetValue<long>(out var signed) && signed >= 0)
                return CheckUnsigned((ulong)signed);
            if (value.TryGetValue<ulong>(out var unsigned))
                return CheckUnsigned(unsigned);
            if (value.TryGetValue<uint>(out var small))
                return CheckUnsigned(small);
            throw InvalidVersion();
        }

        private int CheckUnsigned(ulong version) => version <= (ulong)Version
            ? (int)version
            : throw FutureVersion(version.ToString());

        private static JsonException InvalidVersion() => new JsonException("JsonVersion must be a non-negative integer.");

        private NotSupportedException FutureVersion(string version) =>
            new NotSupportedException($"JsonVersion {version} is newer than the supported version {Version}.");

        /// <summary>Читает данные из принадлежащего вызывающему коду документа. Метод изменяет его на месте.</summary>
        public T Deserialize(JsonObject json)
        {
            var version = ReadVersion(json);
            while (version < Version)
            {
                version++;
                try
                {
                    json = _migrate(version, json) ?? throw new JsonException("Migration returned null.");
                    json[VersionKey] = version;
                }
                catch (Exception error) when (error is not OutOfMemoryException && error is not OperationCanceledException)
                {
                    throw new JsonException($"Migrate_{version} failed.", error);
                }
            }

            // Служебное поле не должно попадать в JsonExtensionData или нарушать строгую схему.
            json.Remove(VersionKey);
            return json.Deserialize(_typeInfo) ?? throw new JsonException("Expected a non-null model.");
        }

        public T Deserialize(string text) => Deserialize(RequireObject(JsonNode.Parse(text)));

        public string Serialize(T value) => ToDocument(value).ToJsonString();

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            Deserialize(RequireObject(JsonNode.Parse(ref reader)));

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            ToDocument(value).WriteTo(writer);

        private JsonObject ToDocument(T value)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            var json = RequireObject(JsonSerializer.SerializeToNode(value, _typeInfo));
            if (json.ContainsKey(VersionKey))
                throw new JsonException("JsonVersion is reserved by Unigrations.");
            json[VersionKey] = Version;
            return json;
        }

        private static JsonObject RequireObject(JsonNode node) =>
            node as JsonObject ?? throw new JsonException("Expected a JSON object.");
    }
}
