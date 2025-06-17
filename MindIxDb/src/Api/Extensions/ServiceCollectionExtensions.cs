using MindIxDb.Application.Interfaces;
using MindIxDb.Application.Mappings;
using MindIxDb.Application.Services;
using MindIxDb.Infrastructure.Repositories;

namespace MindIxDb.Api.Extensions;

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
        services.AddAutoMapper(typeof(ProjectMappingProfile));
        services.AddHttpContextAccessor();

        return services;
    }
}