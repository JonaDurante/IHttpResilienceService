using System;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Pollky.Services;

namespace Pollky.Extensions;

public static class ServiceCollectionExtensions
{
    private const string PollkyClientName = "pollky";

    /// <summary>
    /// Registers the Pollky resilience service, retry policy, and named HttpClient.
    /// Optionally provide a custom <see cref="IRetryPolicy"/> to override the default
    /// exponential-backoff strategy.
    /// </summary>
    public static IServiceCollection AddPollky(
        this IServiceCollection services,
        JsonSerializerOptions? jsonOptions = null,
        IRetryPolicy? retryPolicy = null)
    {
        services.AddHttpClient(PollkyClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.Add("User-Agent", "Pollky/1.0");
        });

        services.AddSingleton(jsonOptions ?? new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        services.AddSingleton<IRetryPolicy>(retryPolicy ?? new DefaultRetryPolicy());
        services.AddSingleton<IPollkyService, PollkyService>();
        return services;
    }
}