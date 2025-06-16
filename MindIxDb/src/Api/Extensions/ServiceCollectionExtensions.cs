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
        
        // Утилиты
        services.AddSingleton<IHashIdEncoder, HashIdEncoder>();
        services.AddHttpContextAccessor();

        return services;
    }
}