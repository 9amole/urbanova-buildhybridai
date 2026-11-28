using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentAssertions;

namespace Urbanova.UnitTests;

internal static class AiContractFixtures
{
    public const string DirectoryName = "Fixtures/AiEngine/8d42852/Contract";

    public static string Directory { get; } = Path.Combine(AppContext.BaseDirectory, DirectoryName);

    public static string ReadRaw(string fileName) => File.ReadAllText(Path.Combine(Directory, fileName));

    public static byte[] ReadBytes(string fileName) => File.ReadAllBytes(Path.Combine(Directory, fileName));

    /// <summary>Parses a fixture JSON document; the caller disposes it.</summary>
    public static JsonDocument LoadDocument(string fileName) => JsonDocument.Parse(ReadRaw(fileName));

    /// <summary>Reads a schema fixture and returns its root object properties as name → element.</summary>
    public static JsonObject LoadObject(string fileName) => JsonNode.Parse(ReadRaw(fileName))!.AsObject();

    /// <summary>Loads the manifest.json in the fixture directory.</summary>
    public static JsonDocument LoadManifest() => JsonDocument.Parse(ReadRaw("manifest.json"));
}

internal static class AiContractSchemaExtensions
{
    /// <summary>Enumerates the string values of a JSON array node (e.g. a schema <c>enum</c> list).</summary>
    public static IEnumerable<string> EnumStrings(this JsonNode? node) =>
        node?.AsArray().Select(element => element.GetValue<string>()) ?? [];

    /// <summary>Member names of a JSON object node (works for <c>JsonObject</c> and <c>JsonNode</c> alike).</summary>
    public static IEnumerable<string> MemberNames(this JsonNode? node) =>
        node?.AsObject().Select(pair => pair.Key) ?? [];

    /// <summary>The <c>JsonPropertyName</c> wire names of the public instance properties that carry one.</summary>
    public static string[] GetJsonPropertyNames(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetCustomAttributes<JsonPropertyNameAttribute>().Any())
            .Select(property => property.GetCustomAttributes<JsonPropertyNameAttribute>().First().Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
}
