using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Unigrations.Generator
{
    [Generator(LanguageNames.CSharp)]
    public sealed class MigrationGenerator : IIncrementalGenerator
    {
        private const string Prefix = "Migrate_";

        private static readonly DiagnosticDescriptor Model = Error("UNI001", "Invalid migration model",
            "'{0}' must be a non-generic, non-abstract, top-level partial class");
        private static readonly DiagnosticDescriptor Version = Error("UNI002", "Invalid migration version",
            "'{0}' must specify a non-negative version");
        private static readonly DiagnosticDescriptor Signature = Error("UNI003", "Invalid migration method",
            "'{0}' must be private static JsonObject Migrate_N(JsonObject json), with a unique N between 1 and {1}");
        private static readonly DiagnosticDescriptor Missing = Error("UNI004", "Missing migration",
            "'{0}' is missing Migrate_{1}. Implement each step up to version {2}");
        private static readonly DiagnosticDescriptor Reserved = Error("UNI005", "Reserved name",
            "'{0}' is reserved by Unigrations");

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var models = context.SyntaxProvider.ForAttributeWithMetadataName("Unigrations.MigratableAttribute",
                static (node, _) => node is TypeDeclarationSyntax, static (match, _) => match);
            context.RegisterSourceOutput(models, static (output, match) => Generate(output, match));
        }

        private static DiagnosticDescriptor Error(string id, string title, string message) =>
            new DiagnosticDescriptor(id, title, message, "Unigrations", DiagnosticSeverity.Error, true);

        private static void Generate(SourceProductionContext output, GeneratorAttributeSyntaxContext match)
        {
            var type = (INamedTypeSymbol)match.TargetSymbol;
            var declaration = (TypeDeclarationSyntax)match.TargetNode;
            var location = declaration.Identifier.GetLocation();
            if (!(declaration is ClassDeclarationSyntax) || type.ContainingType != null || type.IsGenericType ||
                type.IsAbstract || type.IsStatic || !declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                output.ReportDiagnostic(Diagnostic.Create(Model, location, type.Name));
                return;
            }

            var args = match.Attributes[0].ConstructorArguments;
            if (args.Length != 1 || !(args[0].Value is int version) || version < 0)
            {
                output.ReportDiagnostic(Diagnostic.Create(Version, location, type.Name));
                return;
            }

            var json = match.SemanticModel.Compilation.GetTypeByMetadataName("System.Text.Json.Nodes.JsonObject");
            var steps = new SortedSet<int>();
            var invalid = false;
            foreach (var member in type.GetMembers())
            {
                output.CancellationToken.ThrowIfCancellationRequested();
                if (member.Name == "MigrationVersion" || member.Name == "CreateMigrationConverter" ||
                    member.Name == "JsonVersion" && !member.IsStatic)
                {
                    output.ReportDiagnostic(Diagnostic.Create(Reserved, member.Locations.FirstOrDefault(), member.Name));
                    invalid = true;
                }

                if (!(member is IMethodSymbol method) || !method.Name.StartsWith(Prefix, StringComparison.Ordinal))
                    continue;

                var suffix = method.Name.Substring(Prefix.Length);
                if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                    number < 1 || number > version || suffix[0] == '0' ||
                    method.DeclaredAccessibility != Accessibility.Private || !method.IsStatic ||
                    method.IsGenericMethod || method.ReturnsByRef || method.ReturnsByRefReadonly ||
                    method.Parameters.Length != 1 || method.Parameters[0].RefKind != RefKind.None ||
                    !SymbolEqualityComparer.Default.Equals(method.ReturnType, json) ||
                    !SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, json) ||
                    !steps.Add(number))
                {
                    output.ReportDiagnostic(Diagnostic.Create(Signature, method.Locations.FirstOrDefault(), method.Name, version));
                    invalid = true;
                }
            }

            if (invalid)
                return;

            if (steps.Count != version)
            {
                var missing = 1;
                foreach (var step in steps)
                {
                    if (step != missing)
                        break;
                    missing++;
                }
                output.ReportDiagnostic(Diagnostic.Create(Missing, location, type.Name, missing, version));
                return;
            }

            var ns = type.ContainingNamespace;
            var model = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var code = new StringBuilder("// <auto-generated/>\n");
            if (!ns.IsGlobalNamespace)
                code.Append("namespace ").Append(ns.ToDisplayString()).AppendLine(" {");
            code.Append("partial class @").Append(type.Name).AppendLine(" {")
                .Append("    public const int MigrationVersion = ").Append(version.ToString(CultureInfo.InvariantCulture)).AppendLine(";")
                .Append("    public static global::Unigrations.UnigrationsConverter<").Append(model)
                .Append("> CreateMigrationConverter(global::System.Text.Json.Serialization.Metadata.JsonTypeInfo<")
                .Append(model).AppendLine("> typeInfo) =>")
                .Append("        new global::Unigrations.UnigrationsConverter<").Append(model)
                .AppendLine(">(typeInfo, MigrationVersion, static (step, json) => step switch {");
            foreach (var step in steps)
            {
                var n = step.ToString(CultureInfo.InvariantCulture);
                code.Append("            ").Append(n).Append(" => Migrate_").Append(n).AppendLine("(json),");
            }
            code.AppendLine("            _ => throw new global::System.ArgumentOutOfRangeException(nameof(step))")
                .AppendLine("        });").AppendLine("}");
            if (!ns.IsGlobalNamespace)
                code.AppendLine("}");
            output.AddSource(type.ToDisplayString() + ".Unigrations.g.cs", SourceText.From(code.ToString(), Encoding.UTF8));
        }
    }
}
