namespace STAR.Domain.Documents;

public enum DocumentJobStatus
{
    Queued,
    Processing,
    Completed,
    Failed,
    Cancelled
}

public enum DocumentArtifactType
{
    Txt,
    Docx,
    Pdf,
    Json,
    Csv,
    PreprocessedImage
}
