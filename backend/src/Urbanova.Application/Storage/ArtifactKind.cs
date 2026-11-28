namespace Urbanova.Application.Storage;

/// <summary>
/// The artifact families the foundation must represent. Explicit numeric values keep a future
/// relational metadata store stable; the storage key uses a stable lowercase segment instead.
/// </summary>
public enum ArtifactKind
{
    AnalysisOutput = 1,
    Report = 2,
    GeneratedFile = 3,
    OcrArtifact = 4,
    Image = 5,
    ExportedDocument = 6,
    AiArtifact = 7,
}
