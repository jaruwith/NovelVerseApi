using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Infrastructure.Queries;

namespace NovelVerse.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddScoped<IQuery, Query>();

        return services;
    }
}

