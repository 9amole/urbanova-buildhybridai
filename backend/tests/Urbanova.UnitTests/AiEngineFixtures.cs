namespace Urbanova.UnitTests;

/// <summary>
/// Loads the AI Engine service fixtures under <c>Fixtures/AiEngine/8d42852</c> (see that folder's
/// README.md and manifest.json). The files are byte-for-byte copies of the pinned AI evidence
/// repository (upstream SHA 8d42852).
/// </summary>
internal static class AiEngineFixtures
{
    public const string DirectoryName = "Fixtures/AiEngine/8d42852";

    public const string HealthFileName = "health.json";
    public const string ReadyFileName = "ready.json";
    public const string Error401FileName = "error.401.json";
    public const string Error503FileName = "error.503.json";

    public static string Directory { get; } = Path.Combine(AppContext.BaseDirectory, DirectoryName);

    public static string ReadRaw(string fileName) => File.ReadAllText(Path.Combine(Directory, fileName));

    public static byte[] ReadBytes(string fileName) => File.ReadAllBytes(Path.Combine(Directory, fileName));
}
