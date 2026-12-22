# Unigrations

Keep old Unity saves readable when you rename fields, change their meaning or move data. Unigrations runs the missing migration steps on a JSON object before `System.Text.Json` constructs the current model.

[English and Russian documentation on Notion](https://mashabela.notion.site/Unigrations-43eb35befbee80da8620e77055feb0e9) · [OpenUPM](https://openupm.com/packages/com.codomaster.unigrations/) · [Changelog](CHANGELOG.md)

## Install

Requires Unity 6.7 (`6000.7.0f1`) or later. Uses the built-in `System.Text.Json` and has no UPM dependencies.

From the Unity project root, run

```sh
openupm add com.codomaster.unigrations@1.0.0
```

Or open **Window → Package Management → Package Manager → + → Install package from git URL** and enter `https://github.com/KurbanismailovZaur/Unigrations.git#v1.0.0`.

If your code belongs to an assembly definition, add a reference to `Unigrations`. The package includes a compiled Roslyn generator. Unity runs it when compiling your scripts.

## Migrate a save

Version 1 renames `gold` to `coins`. Version 2 grants returning players 10 energy. New players start with 5.

Put the following types in a C# file.

```csharp
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Unigrations;

[Migratable(2)]
public sealed partial class PlayerData
{
    public int coins;
    public int energy = 5;

    private static JsonObject Migrate_1(JsonObject json)
    {
        json["coins"] = json["gold"]?.GetValue<int>() ?? 0;
        json.Remove("gold");
        return json;
    }

    private static JsonObject Migrate_2(JsonObject json)
    {
        json["energy"] = 10;
        return json;
    }
}

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
[JsonSourceGenerationOptions(IncludeFields = true,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(PlayerData))]
internal partial class PlayerJson : JsonSerializerContext { }
```

Use the generated factory once, then reuse the converter for reading and writing.

```csharp
var converter = PlayerData.CreateMigrationConverter(PlayerJson.Default.PlayerData);
var player = converter.Deserialize("{\"gold\":40}");
var saved = converter.Serialize(player);
```

The input has no version, so both steps run. The resulting document contains the following values. JSON property order is irrelevant.

```json
{"coins":40,"energy":10,"JsonVersion":2}
```

Reading that output skips both steps. A new profile starts with `new PlayerData()`. Serialize it to stamp the current version.

## How it works

- Declare a top-level, concrete, non-generic `partial class`. Use `[Migratable(0)]` for the first schema if no earlier documents exist.
- For a change that needs data conversion, increment the version and add one `private static JsonObject Migrate_N(JsonObject json)` method. Keep previous steps. Missing or invalid steps produce compiler diagnostics.
- The package generates `MigrationVersion` and `CreateMigrationConverter` with direct method calls. The built-in JSON generator supplies the field metadata through `PlayerJson`. No reflection-based migration lookup, manual code generation, or `[Preserve]` on migration methods is needed.
- The root must be a JSON object. Reserve `JsonVersion` for the converter. A missing version means 0. A newer version raises `NotSupportedException`. Keep that file intact. Invalid version values and failed migration steps raise `JsonException`.
- `Deserialize(JsonObject)` consumes the document in place. Pass a deep copy to retain the original. The string overload leaves the input unchanged. The application owns storage, validation, backups and the decision to write the upgraded save.
- Each converter migrates one root. Transform nested data in the root's steps. The converter builds a JSON tree in memory, so measure allocations when using large saves.

## Tests and development

Add `"testables": ["com.codomaster.unigrations"]` to the consumer's `Packages/manifest.json`, preserving existing entries. Run the Play Mode suite from that project's root.

```sh
unity test . --mode PlayMode --filter Unigrations.Tests
```

To change the generator, clone the repository and run the following commands with the .NET 10 SDK. The first command updates the DLL shipped in `Analyzers/`. Commit it together with the source. The second runs the generator diagnostics and a serialization round-trip with the default reflection resolver disabled.

```sh
dotnet build Generator~/Unigrations.Generator.csproj -c Release
dotnet run --project Tests~/Checks.csproj -c Release
```

## License

[MIT](LICENSE.md)
