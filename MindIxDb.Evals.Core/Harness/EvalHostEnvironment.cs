using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Минимальная заглушка IWebHostEnvironment — нужна LangfuseTracing (проверяет IsProduction()).
/// Окружение Development, чтобы поведение совпадало с локальной разработкой.
/// </summary>
public sealed class EvalHostEnvironment : IWebHostEnvironment
{
    public string EnvironmentName { get; set; } = "Development";
    public string ApplicationName { get; set; } = "MindIxDb.Evals";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
