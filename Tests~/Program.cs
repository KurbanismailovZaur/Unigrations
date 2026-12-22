using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unigrations;
using Unigrations.Generator;

[Migratable(1)]
public partial class CheckProfile
{
    public int balance;

    private static JsonObject Migrate_1(JsonObject json) =>
        new JsonObject { ["balance"] = json["old"]?.GetValue<int>() ?? 0 };
}

[JsonSourceGenerationOptions(IncludeFields = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(CheckProfile))]
internal partial class CheckContext : JsonSerializerContext { }

internal static class Program
{
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
        .Split(Path.PathSeparator).Append(typeof(MigratableAttribute).Assembly.Location).Distinct()
        .Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static void Check(string declaration, string expected = null)
    {
        var syntax = CSharpSyntaxTree.ParseText("using Unigrations; using System.Text.Json.Nodes; " + declaration);
        var compilation = CSharpCompilation.Create("Target", new[] { syntax }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new MigrationGenerator().AsSourceGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);
        var result = diagnostics.SingleOrDefault()?.Id;
        if (result != expected)
            throw new Exception($"Expected {expected}, got {result} for {declaration}.");
        if (expected == null)
        {
            var errors = updated.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0 || updated.SyntaxTrees.Count() < 2)
                throw new Exception("Invalid generated source. " + string.Join(" / ", errors.Select(e => e.ToString())));
        }
        Console.WriteLine("OK " + (expected ?? "generated code") + " " + declaration);
    }

    private static void Main()
    {
        if (JsonSerializer.IsReflectionEnabledByDefault)
            throw new Exception("Reflection must be disabled in this test.");

        var converter = CheckProfile.CreateMigrationConverter(CheckContext.Default.CheckProfile);
        var value = converter.Deserialize("{\"old\":71}");
        if (value.balance != 71 || converter.Deserialize(converter.Serialize(value)).balance != 71)
            throw new Exception("Round-trip failed.");
        var options = new JsonSerializerOptions { IncludeFields = true, Converters = { converter } };
        var metadata = new CheckContext(options).CheckProfile;
        if (JsonSerializer.Deserialize(JsonSerializer.Serialize(value, metadata), metadata).balance != 71)
            throw new Exception("Converter round-trip failed.");
        Console.WriteLine("OK System.Text.Json reflection disabled, direct and registered converter.");

        Check("[Migratable(1)] class Model {}", "UNI001");
        Check("[Migratable(0)] partial class Model<T> {}", "UNI001");
        Check("class Outer { [Migratable(0)] partial class Model {} }", "UNI001");
        Check("[Migratable(-1)] partial class Model {}", "UNI002");
        Check("[Migratable(1)] partial class Model { static void Migrate_1() {} }", "UNI003");
        Check("[Migratable(1)] partial class Model { static JsonObject Migrate_01(JsonObject x) => x; }", "UNI003");
        Check("[Migratable(1)] partial class Model { public static JsonObject Migrate_1(JsonObject x) => x; }", "UNI003");
        Check("[Migratable(2)] partial class Model { static JsonObject Migrate_2(JsonObject x) => x; }", "UNI004");
        Check("[Migratable(2147483647)] partial class Model {}", "UNI004");
        Check("[Migratable(0)] partial class Model { public int JsonVersion; }", "UNI005");
        Check("[Migratable(0)] partial class Model { public int MigrationVersion; }", "UNI005");
        Check("[Migratable(0)] partial class Model {}");
        Check("namespace A { [Migratable(1)] partial class Model { static JsonObject Migrate_1(JsonObject x) => x; } } namespace B { [Migratable(0)] partial class Model {} }");
    }
}
