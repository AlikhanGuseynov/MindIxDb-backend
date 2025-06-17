using MindixDb.Application.Interfaces;
using MindIxDb.Application.Mappings;
using MindixDb.Application.Services;
using MindixDb.Infrastructure.Repositories;
using MindIxDb.Infrastructure.Repositories;

namespace API.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        // Репозитории
        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));

        // Сервисы
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IAccessGuard, AccessGuard>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<IProjectRepository, ProjectRepository>();

        // Утилиты
        services.AddSingleton<IHashIdEncoder, HashIdEncoder>();
        services.AddAutoMapper(typeof(ProjectMappingProfile).Assembly);

        return services;
    }
}