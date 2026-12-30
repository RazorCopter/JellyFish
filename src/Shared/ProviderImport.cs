using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using DryIoc;
using FluentValidation.Results;
using Jellyfish.Contracts;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;

namespace Jellyfish.Engine;

/// <summary>Turns the settings stored by a previous installation into a definition of this engine, without contacting anything.</summary>
internal static class ProviderImport
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    /// <summary>Finds the class that implements the provider, among those of this engine.</summary>
    public static T Find<T>(IContainer container, JellyfishImportedProvider provider)
        where T : IProvider
        => container.Resolve<IEnumerable<T>>().FirstOrDefault(p => p.GetType().Name == provider.Implementation && p.ConfigContract.Name == provider.Contract);

    /// <summary>Null when the settings are not valid. The reason may quote them, so it is not told.</summary>
    public static IProviderConfig Read(IProvider implementation, JellyfishImportedProvider provider)
    {
        try
        {
            return JsonSerializer.Deserialize(provider.Settings, implementation.ConfigContract, Options) is IProviderConfig settings
                && !((ValidationResult)settings.Validate()).Errors.Any(e => e is not NzbDroneValidationFailure { IsWarning: true })
                    ? settings
                    : null;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or FormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    public static JellyfishEngineException Refused() => new(JellyfishError.InvalidRequest, "The settings are not valid for this engine");

    // The same options as ProviderRepository, that wrote them.
    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            AllowTrailingCommas = true,
            PropertyNameCaseInsensitive = true,
            DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, true));
        options.Converters.Add(new STJTimeSpanConverter());
        options.Converters.Add(new STJUtcConverter());
        return options;
    }
}
