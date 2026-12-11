using BackEnd.Modules.File.Dto;
using BackEnd.Modules.QuizApp;
using BackEnd.Modules.QuizContent;
using BackEnd.Modules.User;

namespace BackEnd.Modules.File
{
    public class FileCleanupService(
        IServiceScopeFactory scopeFactory,
        ILogger<FileCleanupService> logger) : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
        private readonly ILogger<FileCleanupService> _logger = logger;

        private static readonly TimeZoneInfo VietnamTimeZone = GetVietnamTimeZone();

        private static TimeZoneInfo GetVietnamTimeZone()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var now = TimeZoneInfo.ConvertTime(DateTime.UtcNow, VietnamTimeZone);
                    var nextMidnight = now.Date.AddDays(1);
                    var delay = nextMidnight - now;

                    _logger.LogInformation("Next file cleanup scheduled at {NextMidnight} Vietnam time.", nextMidnight);

                    await Task.Delay(delay, stoppingToken);

                    using var scope = _scopeFactory.CreateScope();

                    var fileService = scope.ServiceProvider.GetRequiredService<FileService>();
                    var userService = scope.ServiceProvider.GetRequiredService<UserService>();
                    var quizService = scope.ServiceProvider.GetRequiredService<QuizService>();
                    var quizContentService = scope.ServiceProvider.GetRequiredService<QuizContentService>();

                    await fileService.CleanupUnusedFilesAsync(
                        FileType.Image,
                        UploadFolder.User,
                        await userService.GetUserImages());

                    await fileService.CleanupUnusedFilesAsync(
                        FileType.Image,
                        UploadFolder.Quiz,
                        await quizService.GetQuizImages());

                    await fileService.CleanupUnusedFilesAsync(
                        FileType.Image,
                        UploadFolder.Content,
                        await quizContentService.GetQuizContentImages());

                    await fileService.CleanupUnusedFilesAsync(
                        FileType.Audio,
                        UploadFolder.Content,
                        await quizContentService.GetQuizContentAudios());

                    _logger.LogInformation("Unused files cleaned.");
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error occurred while cleaning unused files.");
                }
            }
        }
    }
}