using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Definitions.Cardigann;
using NzbDrone.Core.Localization;
using NzbDrone.Core.ThingiProvider;
using Prowlarr.Http.ClientSchema;

namespace Jellyfish.Engine.Prowlarr;

/// <summary>
/// The settings of an indexer or a proxy, field by field, as Prowlarr's own API describes them (SchemaBuilder, and
/// IndexerResourceMapper for the definitions of Cardigann). Secrets go in and never come out.
/// </summary>
internal sealed partial class SourceFields
{
    private const string Unused = "torrentBaseSettings.";
    private static readonly Texts Phrases = new();

    static SourceFields()
    {
        // The labels are read once and kept: this leaves them to be translated at every request.
        var container = new Container();
        container.RegisterInstance<ILocalizationService>(Phrases);
        SchemaBuilder.Initialize(container);
    }

    private readonly List<Entry> _entries = [];

    /// <param name="definition">What is read, and changed by <see cref="Apply"/>.</param>
    public SourceFields(IContainer container, ProviderDefinition definition, string language)
    {
        var dictionary = Phrases.Dictionary(Path.Combine(container.Resolve<IAppFolderInfo>().StartUpFolder, "Localization", "Core"), language);
        string Text(string phrase) => string.IsNullOrWhiteSpace(phrase) ? null : Markup().Replace(Phrases.Resolve(phrase, dictionary), string.Empty);

        var settings = definition.Settings;
        foreach (var mapping in SchemaBuilder.GetFieldMappings(settings.GetType()))
        {
            var field = mapping.Field;
            var value = mapping.GetterFunc(settings);
            if (field.Hidden == "hidden" || (field.Hidden is not null && string.IsNullOrEmpty(value?.ToString())))
            {
                continue;
            }

            var addresses = field.SelectOptionsProviderAction == "getUrls" ? ((definition as IndexerDefinition)?.IndexerUrls ?? []).Where(u => !string.IsNullOrEmpty(u)).ToList() : [];
            var options = field.SelectOptions?.Select(o => new JellyfishSourceOption(Written(o.Value), Text(o.Name))).ToList()
                ?? (addresses.Count > 0 ? addresses.Select(u => new JellyfishSourceOption(u, u)).ToList() : null);
            var type = Nullable.GetUnderlyingType(mapping.PropertyType) ?? mapping.PropertyType;
            var isSecret = type == typeof(string) && options is null
                && (field.Privacy is PrivacyLevel.ApiKey or PrivacyLevel.Password || field.Type == "password" || SecretName().IsMatch(field.Name));
            Add(
                new JellyfishSourceField(
                    field.Name,
                    Text(field.Label) ?? field.Name,
                    Text(field.HelpText),
                    Text(field.Unit),
                    type == typeof(bool) ? "check"
                        : type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type) ? options is null ? "text" : "multi"
                        : options is not null ? "select"
                        : type == typeof(string) ? isSecret ? "secret" : "text"
                        : type == typeof(double) ? "decimal"
                        : "number",
                    field.Advanced,
                    null,
                    false,
                    field.Name.StartsWith(Unused, StringComparison.Ordinal) && !field.Name.EndsWith("Url", StringComparison.Ordinal),
                    options),
                value,
                text => mapping.SetterFunc(settings, Parsed(text, type, mapping.PropertyType)));
        }

        if (settings is CardigannSettings cardigann)
        {
            foreach (var field in (definition as IndexerDefinition)?.ExtraFields ?? [])
            {
                AddExtra(cardigann.ExtraFieldData, field, Text(field.Label) ?? field.Name);
            }

            // Without the definition nobody knows which of the stored values are secret: all of them.
            foreach (var value in cardigann.ExtraFieldData.Where(p => !_entries.Exists(e => e.Field.Name.Equals(p.Key, StringComparison.OrdinalIgnoreCase))))
            {
                if (value.Value is string or JsonElement { ValueKind: JsonValueKind.String })
                {
                    OtherSecrets.Add(value.Value.ToString());
                }
            }
        }
    }

    public IReadOnlyList<JellyfishSourceField> Fields => _entries.ConvertAll(e => e.Field);

    /// <summary>Gets the stored values that must not leave the engine, not even in a message.</summary>
    public IEnumerable<string> Secrets => OtherSecrets.Concat(_entries.Where(e => e.Field.HasSecret).Select(e => e.Stored));

    private List<string> OtherSecrets { get; } = [];

    public string Label(string property)
        => _entries.Find(e => e.Field.Name.Equals(property, StringComparison.OrdinalIgnoreCase))?.Field.Label ?? property;

    /// <returns>Whether something changed.</returns>
    public bool Apply(IReadOnlyDictionary<string, string> values)
    {
        var changed = false;
        foreach (var (name, value) in values)
        {
            var entry = _entries.Find(e => e.Field.Name == name) ?? throw Invalid(name, "unknown setting");
            if ((entry.Field.HasSecret || entry.Field.Type == "secret") && string.IsNullOrEmpty(value))
            {
                continue;
            }

            if ((value ?? string.Empty) == (entry.Stored ?? string.Empty))
            {
                continue;
            }

            // The address of a site: empty would mean the first one, without saying so.
            if (entry.Field is { Name: "baseUrl", Options: not null } && string.IsNullOrEmpty(value))
            {
                throw Invalid(entry.Field.Label, "is not one of the choices");
            }

            if (entry.Field.Options is { } options && !string.IsNullOrEmpty(value)
                && (entry.Field.Type == "multi" ? value.Split(',') : [value]).Any(v => !options.Any(o => o.Value == v)))
            {
                throw Invalid(entry.Field.Label, "is not one of the choices");
            }

            try
            {
                entry.Store(value);
            }
            catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or InvalidCastException)
            {
                throw Invalid(entry.Field.Label, "is not valid");
            }

            changed = true;
        }

        return changed;
    }

    public static JellyfishEngineException Invalid(string label, string problem) => new(JellyfishError.InvalidRequest, $"{label}: {problem}");

    private void AddExtra(Dictionary<string, object> stored, SettingsField field, string label)
    {
        // The others are notes for who reads, or a CAPTCHA to solve.
        if (field.Type is not ("text" or "password" or "checkbox" or "select") || field is { Type: "select", Options: null })
        {
            return;
        }

        var key = stored.Keys.FirstOrDefault(k => k.Equals(field.Name, StringComparison.OrdinalIgnoreCase)) ?? field.Name;
        var choices = field.Type == "select" ? field.Options.OrderBy(o => o.Key).ToList() : null;
        var initial = field.Type switch
        {
            "select" => Written(Math.Max(0, choices.FindIndex(o => o.Key == field.Default))),
            "checkbox" => Written(bool.TryParse(field.Default, out var on) && on),
            _ => field.Default
        };
        Add(
            new JellyfishSourceField(
                field.Name,
                label,
                null,
                null,
                field.Type switch
                {
                    "select" => "select",
                    "checkbox" => "check",
                    "password" => "secret",
                    _ => SecretName().IsMatch(field.Name) || SecretName().IsMatch(label) ? "secret" : "text"
                },
                false,
                null,
                false,
                false,
                choices?.Select((o, i) => new JellyfishSourceOption(Written(i), o.Value)).ToList()),
            stored.TryGetValue(key, out var value) ? value : initial,
            text => stored[key] = field.Type switch
            {
                "select" => long.Parse(text, CultureInfo.InvariantCulture),
                "checkbox" => bool.Parse(text),
                _ => text ?? string.Empty
            });
    }

    private void Add(JellyfishSourceField field, object value, Action<string> store)
    {
        var stored = Written(value);

        // An address with a user or a query, e.g. that of a personal feed.
        var isSecret = field.Type == "secret"
            || (field.Type == "text" && Uri.TryCreate(stored, UriKind.Absolute, out var address) && (address.UserInfo.Length > 0 || address.Query.Length > 1));
        var hasSecret = isSecret && !string.IsNullOrEmpty(stored);

        // An address that the definition no longer lists stays until another one is chosen.
        var options = field is { Type: "select", Options: { } known } && !string.IsNullOrEmpty(stored) && !known.Any(o => o.Value == stored)
            ? [.. known, new JellyfishSourceOption(stored, stored)]
            : field.Options;
        _entries.Add(new Entry(field with { Type = isSecret ? "secret" : field.Type, Value = isSecret ? null : stored, HasSecret = hasSecret, Options = options }, stored, store));
    }

    private static string Written(object value) => value switch
    {
        null => null,
        string text => text,
        bool on => on ? "true" : "false",
        JsonElement json => json.ToString() is var text && json.ValueKind is JsonValueKind.True or JsonValueKind.False ? text.ToLowerInvariant() : text,
        Enum choice => Convert.ToInt32(choice, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        IEnumerable many => string.Join(',', many.Cast<object>().Select(Written)),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    private static object Parsed(string text, Type type, Type declared)
    {
        if (type == typeof(string))
        {
            return text ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return type == typeof(bool) || (type != declared) || !type.IsValueType ? type == typeof(bool) ? false : type.IsValueType ? null : Many(string.Empty, type) : throw new FormatException();
        }

        return type == typeof(bool) ? bool.Parse(text)
            : type == typeof(double) ? double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)
            : type.IsEnum ? Enum.ToObject(type, int.Parse(text, CultureInfo.InvariantCulture))
            : type.IsValueType ? Convert.ChangeType(text, type, CultureInfo.InvariantCulture)
            : Many(text, type);
    }

    private static object Many(string text, Type type)
    {
        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return typeof(IEnumerable<int>).IsAssignableFrom(type) ? parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray()
            : type.IsAssignableFrom(typeof(string[])) ? parts
            : throw new InvalidCastException();
    }

    [GeneratedRegex(@"pass|key|cookie|token|secret|2fa|\bpin\b|auth|rss|feed|additionalparam", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    [GeneratedRegex("</?[a-z][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Markup();

    private sealed record Entry(JellyfishSourceField Field, string Stored, Action<string> Store);

    /// <summary>Stands for the engine's translations while the fields are read, then finds them in its files.</summary>
    private sealed partial class Texts : ILocalizationService
    {
        private const string Mark = "\u0001";
        private readonly ConcurrentDictionary<string, Dictionary<string, string>> _dictionaries = new();

        public Dictionary<string, string> GetLocalizationDictionary() => [];

        public string GetLocalizedString(string phrase) => phrase;

        public string GetLocalizedString(string phrase, Dictionary<string, object> tokens)
            => string.Join(Mark, tokens.Select(t => $"{t.Key}{Mark}{t.Value}").Prepend(phrase));

        public IEnumerable<LocalizationOption> GetLocalizationOptions() => [];

        public Dictionary<string, string> Dictionary(string folder, string language)
        {
            // It becomes the name of a file.
            var name = language is not null && LanguageName().Match(language) is { Success: true } match ? match.Value.ToLowerInvariant() : "en";
            return _dictionaries.GetOrAdd(Path.Combine(folder, name + ".json"), path =>
            {
                var found = Read(Path.Combine(folder, "en.json"));
                foreach (var (key, value) in Read(path))
                {
                    found[key] = value;
                }

                return found;
            });
        }

        public string Resolve(string phrase, Dictionary<string, string> dictionary)
        {
            var parts = phrase.Split(Mark);
            var text = dictionary.GetValueOrDefault(parts[0], parts[0]).Replace("{appName}", "Prowlarr", StringComparison.Ordinal);
            for (var i = 1; i + 1 < parts.Length; i += 2)
            {
                text = text.Replace($"{{{parts[i]}}}", parts[i + 1], StringComparison.Ordinal);
            }

            return text;
        }

        private static Dictionary<string, string> Read(string path)
            => File.Exists(path) ? new(JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)), StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);

        [GeneratedRegex("^[a-z]{2}(?=$|[-_])", RegexOptions.IgnoreCase)]
        private static partial Regex LanguageName();
    }
}
