namespace BackEnd.Modules.File.Dto;

public class FileImportResult
{
    public int Imported { get; set; }
    public int Skipped { get; set; }
    public long TotalExtractedSize { get; set; }
}