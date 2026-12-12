using System.IO.Compression;
using BackEnd.Modules.File.Dto;

namespace BackEnd.Modules.File
{
    public class FileService(IConfiguration configuration)
    {
        private readonly string _imageRoot =
            Path.GetFullPath(configuration["FileUpload:ImageUploadDir"]
                ?? "wwwroot/uploads/images");

        private readonly string _audioRoot =
            Path.GetFullPath(configuration["FileUpload:AudioUploadDir"]
                ?? "wwwroot/uploads/audio");

        private string GetFolderPath(FileType type, UploadFolder folder)
        {
            var root = type == FileType.Image ? _imageRoot : _audioRoot;

            return Path.Combine(
                root,
                folder.ToString().ToLowerInvariant()
            );
        }

        private readonly Dictionary<FileType, string[]> _allowedExtensions = new()
        {
            { FileType.Image, [".jpg", ".jpeg", ".png"] },
            { FileType.Audio, [".mp3", ".wav", ".ogg"] }
        };

        private readonly Dictionary<FileType, long> _maxFileSize = new()
        {
            { FileType.Image, 5 * 1024 * 1024 },
            { FileType.Audio, 50 * 1024 * 1024 }
        };

        private readonly Dictionary<UploadFolder, HashSet<string>> _protectedFiles = new()
        {
            {
                UploadFolder.User,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "admin.png",
                    "user.png"
                }
            },
            {
                UploadFolder.Quiz,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "empty.jpg"
                }
            }
        };

        public async Task<FileImportResult> ImportZipAsync(
            Stream zipStream,
            CancellationToken cancellationToken = default)
        {
            const long maxTotalSize = 500L * 1024 * 1024;
            const int maxEntries = 10000;

            var imported = 0;
            var skipped = 0;
            long totalSize = 0;

            using var archive = new ZipArchive(
                zipStream,
                ZipArchiveMode.Read,
                leaveOpen: true
            );

            if (archive.Entries.Count > maxEntries)
                throw new BadHttpRequestException("Too many files in ZIP.");

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var entryName = entry.FullName.Replace('\\', '/');

                // Skip directory entries
                if (entryName.EndsWith('/'))
                    continue;

                var parts = entryName.Split('/');

                // Expected: images/user/file.png or audio/quiz/file.mp3
                if (parts.Length < 3)
                {
                    skipped++;
                    continue;
                }

                var type = parts[0].ToLowerInvariant() switch
                {
                    "images" => FileType.Image,
                    "audio" => FileType.Audio,
                    _ => (FileType?)null
                };

                if (type == null)
                {
                    skipped++;
                    continue;
                }

                // Prevent directory traversal
                if (parts.Any(p =>
                    string.IsNullOrWhiteSpace(p) ||
                    p == "." ||
                    p == ".."))
                {
                    skipped++;
                    continue;
                }

                var fileType = type.Value;
                var extension = Path.GetExtension(parts[^1]).ToLowerInvariant();

                if (!_allowedExtensions[fileType].Contains(extension))
                {
                    skipped++;
                    continue;
                }

                // Respect existing image/audio size limits
                if (entry.Length == 0 ||
                    entry.Length > _maxFileSize[fileType])
                {
                    skipped++;
                    continue;
                }

                totalSize += entry.Length;

                if (totalSize > maxTotalSize)
                    throw new BadHttpRequestException(
                        "ZIP exceeds the maximum total extracted size."
                    );

                var root = fileType == FileType.Image
                    ? _imageRoot
                    : _audioRoot;

                // Remove the first segment (images/ or audio/)
                var relativePath = Path.Combine([.. parts.Skip(1)]);

                var destination = Path.GetFullPath(
                    Path.Combine(root, relativePath)
                );

                var rootPrefix = Path.GetFullPath(root)
                    .TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;

                if (!destination.StartsWith(
                    rootPrefix,
                    OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal))
                {
                    skipped++;
                    continue;
                }

                // Never overwrite existing files
                if (System.IO.File.Exists(destination))
                {
                    skipped++;
                    continue;
                }

                var directory = Path.GetDirectoryName(destination)!;

                Directory.CreateDirectory(directory);

                try
                {
                    await using var input = entry.Open();

                    await using var output = new FileStream(
                        destination,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        81920,
                        useAsync: true
                    );

                    await input.CopyToAsync(output, cancellationToken);

                    imported++;
                }
                catch (IOException)
                {
                    skipped++;
                }
            }

            return new FileImportResult
            {
                Imported = imported,
                Skipped = skipped,
                TotalExtractedSize = totalSize
            };
        }

        public async Task<string> UploadAsync(IFormFile file, UploadFolder folder, FileType type)
        {
            Validate(file, type);

            var folderPath = GetFolderPath(type, folder);

            Directory.CreateDirectory(folderPath);

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();

            var fileName = $"{Guid.NewGuid()}{extension}";

            var fullPath = Path.Combine(folderPath, fileName);

            await using var stream = new FileStream(fullPath, FileMode.Create);

            await file.CopyToAsync(stream);

            return fileName;
        }

        private void Validate(IFormFile file, FileType type)
        {
            if (file == null)
                throw new BadHttpRequestException("No file uploaded.");

            if (file.Length == 0)
                throw new BadHttpRequestException("File is empty.");

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();

            if (!_allowedExtensions[type].Contains(extension))
                throw new BadHttpRequestException("Invalid file extension.");

            if (type == FileType.Image && !file.ContentType.StartsWith("image/"))
                throw new BadHttpRequestException("Invalid image.");

            if (type == FileType.Audio && !file.ContentType.StartsWith("audio/"))
                throw new BadHttpRequestException("Invalid audio.");

            if (file.Length > _maxFileSize[type])
                throw new BadHttpRequestException("File exceeds maximum size.");
        }

        public Task CleanupUnusedFilesAsync(FileType type, UploadFolder folder,IEnumerable<string> usedFiles)
        {
            var folderPath = GetFolderPath(type, folder);

            if (!Directory.Exists(folderPath))
                return Task.CompletedTask;

            var used = usedFiles
                .Select(Path.GetFileName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var protectedFiles = _protectedFiles.TryGetValue(
                folder,
                out var files
            ) ? files : [];

            foreach (var file in Directory.GetFiles(folderPath))
            {
                var fileName = Path.GetFileName(file);

                if (protectedFiles.Contains(fileName))
                    continue;

                if (!used.Contains(fileName))
                    System.IO.File.Delete(file);
            }

            return Task.CompletedTask;
        }
    }
}