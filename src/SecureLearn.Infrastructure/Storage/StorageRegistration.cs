using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Uploads;

namespace SecureLearn.Infrastructure.Storage;

internal static class StorageRegistration
{
    public static IServiceCollection AddFileStorage(this IServiceCollection services)
    {
        // Bound to the "Uploads" section and checked at startup: a bad size or an empty root stops the app, not the first upload.
        services.AddOptions<UploadOptions>()
            .BindConfiguration(UploadOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IFileStorage, LocalFileStorage>();
        return services;
    }
}
