using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using DryIoc;
using FluentValidation;
using FluentValidation.Results;
using Jellyfish.Contracts;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Profiles.Delay;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tags;

namespace Jellyfish.Engine;

/// <summary>
/// The settings pages (docs/decisioni/0009), for movies and series. The rules are those of the engine: its services, its
/// validators and the resources of its own API, compiled here. Only the lists of rules that its web controllers hold are
/// repeated. What differs between the two engines is in the other part of this class, next to each adapter.
/// </summary>
internal sealed partial class LibrarySettings(IContainer container) : ILibrarySettings
{
    // Kept with the profiles it points to, so that a copy of the engine's database holds both.
    private const string DefaultKey = "jellyfishdefaultprofile";
    private const int GlobalDelay = 1;

    // A script is a program that the server runs on each import: it is not for a web page to choose it.
    private static readonly string[] Reserved = ["Id", "ResourceName", "UseScriptImport", "ScriptImportPath", "PathsDefaultStatic"];

    private IQualityProfileService Profiles => container.Resolve<IQualityProfileService>();

    private ICustomFormatService Formats => container.Resolve<ICustomFormatService>();

    private IDelayProfileService Delays => container.Resolve<IDelayProfileService>();

    private IQualityDefinitionService Definitions => container.Resolve<IQualityDefinitionService>();

    private INamingConfigService Naming => container.Resolve<INamingConfigService>();

    private IConfigService Config => container.Resolve<IConfigService>();

    public static QualityProfile Default(IContainer container)
    {
        var profiles = container.Resolve<IQualityProfileService>().All();
        var stored = container.Resolve<IConfigRepository>().Get(DefaultKey)?.Value;
        return profiles.Find(p => p.Id.ToString(CultureInfo.InvariantCulture) == stored) ?? profiles[0];
    }

    public static QualityProfile FindProfile(IContainer container, string name)
        => container.Resolve<IQualityProfileService>().All().Find(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public int DefaultProfile
    {
        get => Default(container).Id;
        set => Guard(() => container.Resolve<IConfigRepository>().Upsert(DefaultKey, Profiles.Get(value).Id.ToString(CultureInfo.InvariantCulture)));
    }

    public string Get(JellyfishSettingsKind kind) => Json(kind switch
    {
        JellyfishSettingsKind.Profiles => Profiles.All().ToResource(),
        JellyfishSettingsKind.Formats => Formats.All().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToResource(true),
        JellyfishSettingsKind.Definitions => ReadDefinitions(),
        JellyfishSettingsKind.Delays => Delays.All().OrderBy(d => d.Order).Select(ToNode).ToList(),
        JellyfishSettingsKind.Naming => Naming.GetConfig().ToResource(),
        _ => MediaManagementConfigResourceMapper.ToResource(Config)
    });

    public string GetTemplate(JellyfishSettingsKind kind)
    {
        switch (kind)
        {
            case JellyfishSettingsKind.Profiles:
                return Json(new { Profile = Template().ToResource(), Languages = ProfileLanguages() });
            case JellyfishSettingsKind.Formats:
                SchemaBuilder.Initialize(container);
                return Json(Conditions().OrderBy(c => c.Order).Select(c => c.ToSchema()).ToList());
            default:
                throw Invalid("Nothing to start from");
        }
    }

    public int Save(JellyfishSettingsKind kind, int id, string json) => Guard(() =>
    {
        switch (kind)
        {
            case JellyfishSettingsKind.Profiles:
                var profile = Read<QualityProfileResource>(json);
                if (profile.FormatItems?.Contains(null) == true || profile.Items?.Exists(i => i is null || i.Items?.Contains(null) == true) == true)
                {
                    throw Invalid("Empty item in the profile");
                }

                profile.Id = id;
                Check(profile);
                return Store(profile.ToModel());

            case JellyfishSettingsKind.Formats:
                SchemaBuilder.Initialize(container);
                var format = Read<CustomFormatResource>(json);
                format.Id = id;
                Check(format);
                var model = format.ToModel(Conditions());
                Check(model);
                return Store(model);

            case JellyfishSettingsKind.Definitions:
                SaveDefinitions(json);
                return 0;

            case JellyfishSettingsKind.Delays:
                var delay = Read<DelayProfileResource>(json);
                delay.Id = id;
                delay.Tags = Read<LabelledDelay>(json).Labels?.Select(TagId).ToHashSet() ?? [];
                Check(delay);
                return Store(delay.ToModel());

            case JellyfishSettingsKind.Naming:
                var naming = Read<NamingConfigResource>(json);
                Check(naming);
                Store(naming);
                return 0;

            default:
                var files = Read<MediaManagementConfigResource>(json);
                Check(files, true);
                Store(files);
                return 0;
        }
    });

    public void Delete(JellyfishSettingsKind kind, int id) => Guard(() =>
    {
        switch (kind)
        {
            case JellyfishSettingsKind.Profiles:
                _ = Profiles.Get(id);
                if (Profiles.All().Count == 1)
                {
                    throw Invalid("The last profile cannot be deleted");
                }

                Profiles.Delete(id);
                break;
            case JellyfishSettingsKind.Formats:
                Formats.Delete(id);
                break;
            case JellyfishSettingsKind.Delays when id == GlobalDelay:
                throw Invalid("Cannot delete global delay profile");
            case JellyfishSettingsKind.Delays:
                _ = Delays.Get(id);
                Delays.Delete(id);
                break;
            default:
                throw Invalid("This cannot be deleted");
        }

        return true;
    });

    public string PreviewNaming(string json) => Guard(() =>
    {
        var naming = Read<NamingConfigResource>(json);
        Check(naming);
        return Json(Sample(naming.ToModel()));
    });

    public JellyfishSettingsChange ImportFormat(JellyfishImportedFormat format, bool apply)
    {
        SchemaBuilder.Initialize(container);
        CustomFormat model;
        try
        {
            model = new CustomFormat { Name = format.Name, IncludeCustomFormatWhenRenaming = format.InFileNames, Specifications = Stored(format.Conditions) };
            var known = Formats.All().Find(f => f.Name == format.Name);
            model.Id = known?.Id ?? 0;
            Check(model.ToResource(true));
            Check(model);
            return Change(
                known is null ? null : Differences(known.ToResource(true), model.ToResource(true)),
                () => { },
                () => Store(model),
                apply);
        }
        catch (Exception e) when (e is ValidationException or JsonException or ArgumentException or TypeLoadException or InvalidOperationException or TargetInvocationException)
        {
            return new JellyfishSettingsChange(JellyfishChange.Refused, ["conditions"]);
        }
    }

    public JellyfishSettingsChange ImportProfile(JellyfishImportedProfile profile, bool apply)
    {
        var known = FindProfile(container, profile.Name);
        var model = Template();
        var items = Items(profile, model);
        var allowed = items.FindAll(i => i.Allowed);
        if (string.IsNullOrWhiteSpace(profile.Name) || allowed.Count == 0)
        {
            return new JellyfishSettingsChange(JellyfishChange.Refused, ["items"]);
        }

        model.Id = known?.Id ?? 0;
        model.Name = profile.Name;
        model.UpgradeAllowed = profile.UpgradeAllowed;
        model.Items = items;
        model.Cutoff = Number(allowed.Find(i => Number(i) == profile.Cutoff) ?? allowed[^1]);
        model.MinFormatScore = profile.MinFormatScore;
        model.CutoffFormatScore = profile.CutoffFormatScore;
        model.MinUpgradeFormatScore = Math.Max(1, profile.MinUpgradeFormatScore);
        SetLanguage(model, profile.Language);
        foreach (var item in model.FormatItems)
        {
            item.Score = profile.Scores.GetValueOrDefault(item.Format.Name);
        }

        // Before the formats are imported some scores cannot be stored yet: they are compared by name.
        List<string> changed = null;
        if (known is not null)
        {
            changed = Differences(known.ToResource(), model.ToResource()).Where(f => f != nameof(QualityProfileResource.FormatItems)).ToList();
            var scores = known.FormatItems.Where(i => i.Score != 0).ToDictionary(i => i.Format.Name, i => i.Score);
            var wanted = profile.Scores.Where(s => s.Value != 0).ToDictionary(s => s.Key, s => s.Value);
            if (scores.Count != wanted.Count || scores.Any(s => wanted.GetValueOrDefault(s.Key) != s.Value))
            {
                changed.Add(nameof(QualityProfileResource.FormatItems));
            }
        }

        return Change(
            changed,
            () => Check(model.ToResource(), apply ? null : profile.Scores.Values.ToList()),
            () => Store(model),
            apply);
    }

    public JellyfishSettingsChange ImportDelay(JellyfishImportedDelay delay, bool apply)
    {
        var labels = delay.Tags.Select(t => t.ToLowerInvariant()).ToHashSet();
        var known = Delays.All().Find(d => labels.Count == 0 ? d.Id == GlobalDelay : Labels(d).ToHashSet().SetEquals(labels));
        var resource = new DelayProfileResource
        {
            Id = known?.Id ?? 0,
            EnableUsenet = delay.EnableUsenet,
            EnableTorrent = delay.EnableTorrent,
            PreferredProtocol = (NzbDrone.Core.Indexers.DownloadProtocol)delay.PreferredProtocol,
            UsenetDelay = delay.UsenetDelay,
            TorrentDelay = delay.TorrentDelay,
            BypassIfHighestQuality = delay.BypassIfHighestQuality,
            BypassIfAboveCustomFormatScore = delay.BypassIfAboveCustomFormatScore,
            MinimumCustomFormatScore = delay.MinimumCustomFormatScore,
            Order = known?.Order ?? 0,
            Tags = known?.Tags ?? []
        };

        // The new tags are written only once everything else is right: until then a number that nobody has stands for them.
        var tags = container.Resolve<ITagRepository>();
        var numbers = known?.Tags ?? labels.Select((l, i) => tags.FindByLabel(l)?.Id ?? -1 - i).ToHashSet();
        return Change(
            known is null ? null : Differences(known.ToResource(), resource),
            () =>
            {
                resource.Tags = numbers;
                Check(resource);
            },
            () =>
            {
                resource.Tags = labels.Select(TagId).ToHashSet();
                Store(resource.ToModel());
            },
            apply);
    }

    public JellyfishSettingsChange ImportDefinition(JellyfishImportedDefinition definition, bool apply)
    {
        if (ReadDefinitions().Find(d => d.Quality.Id == definition.Quality) is not { } known)
        {
            return new JellyfishSettingsChange(JellyfishChange.Refused, ["quality"]);
        }

        var wanted = known.ToModel();
        wanted.Title = string.IsNullOrWhiteSpace(definition.Title) ? known.Title : definition.Title;
        var changed = wanted.Title == known.Title ? new List<string>() : [nameof(known.Title)];
        if (definition.Sizes is { } sizes)
        {
            (wanted.MinSize, wanted.PreferredSize, wanted.MaxSize) = (sizes.Min, sizes.Preferred, sizes.Max);
            if (known.SizesDiffer || (known.MinSize, known.PreferredSize, known.MaxSize) != (sizes.Min, sizes.Preferred, sizes.Max))
            {
                changed.Add("Sizes");
            }
        }

        return Change(
            changed,
            () => Check(new QualityDefinitionResourceValidator().Validate(wanted.ToResource())),
            () => Store([wanted], definition.Sizes is null ? [] : [wanted]),
            apply);
    }

    public JellyfishSettingsChange ImportValues(JellyfishSettingsKind kind, IReadOnlyDictionary<string, string> values, bool apply)
    {
        if (kind == JellyfishSettingsKind.Naming)
        {
            var naming = Naming.GetConfig().ToResource();
            Fill(naming, values);
            return Change(Differences(Naming.GetConfig().ToResource(), naming), () => Check(naming), () => Store(naming), apply);
        }

        var files = MediaManagementConfigResourceMapper.ToResource(Config);
        Fill(files, values);

        // Whether the recycle bin can be written is found by writing a file in it: not for a preview.
        return Change(Differences(MediaManagementConfigResourceMapper.ToResource(Config), files), () => Check(files, apply), () => Store(files), apply);
    }

    /// <param name="fields">What is different from what is there; null when there is nothing.</param>
    /// <param name="check">The rules of the engine, for the preview too: it must not promise what would then be refused.</param>
    private static JellyfishSettingsChange Change(IReadOnlyList<string> fields, Action check, Action store, bool apply)
    {
        if (fields is { Count: 0 })
        {
            return new JellyfishSettingsChange(JellyfishChange.None, []);
        }

        try
        {
            check();
        }
        catch (ValidationException e)
        {
            return new JellyfishSettingsChange(JellyfishChange.Refused, e.Errors.Select(f => string.IsNullOrEmpty(f.PropertyName) ? f.ErrorMessage : f.PropertyName).Distinct().ToList());
        }
        catch (JellyfishEngineException e) when (e.Kind == JellyfishError.InvalidRequest)
        {
            return new JellyfishSettingsChange(JellyfishChange.Refused, [e.Message]);
        }

        if (apply)
        {
            store();
        }

        return new JellyfishSettingsChange(fields is null ? JellyfishChange.Add : JellyfishChange.Replace, fields ?? []);
    }

    private static List<string> Differences<T>(T one, T other)
        => typeof(T).GetProperties()
            .Where(p => !Reserved.Contains(p.Name) && STJson.ToJson(p.GetValue(one)) != STJson.ToJson(p.GetValue(other)))
            .Select(p => p.Name)
            .ToList();

    /// <summary>The old values are texts, whatever their type is. One that cannot be read leaves what is there.</summary>
    private static void Fill<T>(T resource, IReadOnlyDictionary<string, string> values)
    {
        var known = values.ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var property in typeof(T).GetProperties().Where(p => !Reserved.Contains(p.Name)))
        {
            if (!known.TryGetValue(property.Name, out var text) || text is null)
            {
                continue;
            }

            var type = property.PropertyType;
            object value = type == typeof(string) ? text
                : type == typeof(bool) ? text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase)
                : type == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number
                : type == typeof(double) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) ? real
                : type.IsEnum && Enum.TryParse(type, text, true, out var choice) && Enum.IsDefined(type, choice) ? choice
                : null;
            if (value is not null)
            {
                property.SetValue(resource, value);
            }
        }
    }

    /// <summary>The qualities of an old profile, in its order. Those it does not know come first, not allowed; those unknown here go.</summary>
    private static List<QualityProfileQualityItem> Items(JellyfishImportedProfile profile, QualityProfile template)
    {
        var missing = template.Items.SelectMany(i => i.Quality is null ? i.Items : [i]).ToDictionary(i => i.Quality.Id);
        var items = new List<QualityProfileQualityItem>();
        foreach (var item in profile.Items)
        {
            if (item.Quality is not null)
            {
                items.AddRange(Take(item, item.Allowed));
                continue;
            }

            var members = item.Items.SelectMany(i => Take(i, item.Allowed)).ToList();
            if (members.Count > 1 && item.GroupId > 0 && !string.IsNullOrWhiteSpace(item.Name))
            {
                items.Add(new QualityProfileQualityItem { Id = item.GroupId, Name = item.Name, Allowed = item.Allowed, Items = members });
            }
            else
            {
                items.AddRange(members);
            }
        }

        foreach (var item in missing.Values)
        {
            item.Allowed = false;
        }

        return [.. missing.Values, .. items];

        IEnumerable<QualityProfileQualityItem> Take(JellyfishImportedQuality item, bool allowed)
        {
            if (item.Quality is not { } id || !missing.Remove(id, out var found))
            {
                return [];
            }

            found.Allowed = allowed;
            if (item.Sizes is { } sizes)
            {
                SetSizes(found, sizes);
            }

            return [found];
        }
    }

    private static int Number(QualityProfileQualityItem item) => item.Quality?.Id ?? item.Id;

    private QualityProfile Template() => Profiles.GetDefaultProfile(string.Empty);

    private List<ICustomFormatSpecification> Conditions() => container.Resolve<IEnumerable<ICustomFormatSpecification>>().ToList();

    /// <summary>The same reading as the engine's own database.</summary>
    private static List<ICustomFormatSpecification> Stored(string conditions)
        => new NzbDrone.Core.Datastore.Converters.EmbeddedDocumentConverter<List<ICustomFormatSpecification>>(
            new NzbDrone.Core.Datastore.Converters.CustomFormatSpecificationListConverter()).Parse(conditions);

    private int Store(QualityProfile profile)
    {
        if (profile.Id == 0)
        {
            return Profiles.Add(profile).Id;
        }

        _ = Profiles.Get(profile.Id);
        Profiles.Update(profile);
        return profile.Id;
    }

    private int Store(CustomFormat format)
    {
        if (format.Id == 0)
        {
            return Formats.Insert(format).Id;
        }

        _ = Formats.GetById(format.Id);
        Formats.Update(format);
        return format.Id;
    }

    private int Store(DelayProfile delay)
    {
        if (delay.Id == 0)
        {
            return Delays.Add(delay).Id;
        }

        delay.Order = Delays.Get(delay.Id).Order;
        return Delays.Update(delay).Id;
    }

    private void Store(NamingConfigResource naming)
    {
        naming.Id = Naming.GetConfig().Id;
        Naming.Save(naming.ToModel());
    }

    private void Store(MediaManagementConfigResource files)
        => Config.SaveConfigDictionary(typeof(MediaManagementConfigResource).GetProperties()
            .Where(p => !Reserved.Contains(p.Name))
            .ToDictionary(p => p.Name, p => p.GetValue(files) ?? string.Empty));

    /// <param name="scores">Those that the formats will have, when some of them are not here yet.</param>
    private void Check(QualityProfileResource profile, IReadOnlyCollection<int> scores = null)
    {
        profile.Items ??= [];
        profile.FormatItems ??= [];
        if (profile.Items.Any(i => i is null || i.Items is null || (i.Quality is null ? i.Id <= 0 || i.Items.Any(q => q?.Quality is null) : i.Id != 0)))
        {
            throw Invalid("Items: each one must be a quality, or a group with an ID and its qualities");
        }

        // As QualityProfileController.
        var rules = new InlineValidator<QualityProfileResource>();
        rules.RuleFor(c => c.Name).NotEmpty();
        rules.RuleFor(c => c.Name).Must((p, name) => !Profiles.All().Any(o => o.Id != p.Id && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))).WithMessage("Must be unique.");
        rules.RuleFor(c => c.MinUpgradeFormatScore).GreaterThanOrEqualTo(1);
        rules.RuleFor(c => c.Cutoff).ValidCutoff();
        rules.RuleFor(c => c.Items).ValidItems();
        rules.RuleFor(c => c.FormatItems).Must(items => Formats.All().Select(f => f.Id).ToHashSet().SetEquals(items.Select(i => i.Format)))
            .WithMessage("All Custom Formats and no extra ones need to be present inside your Profile! Try refreshing your browser.");
        rules.RuleFor(c => c).Custom((p, context) =>
        {
            var given = scores ?? p.FormatItems.Select(i => i.Score).ToList();
            if (given.Where(s => s > 0).Sum() < p.MinFormatScore && given.DefaultIfEmpty().Max() < p.MinFormatScore)
            {
                context.AddFailure("Minimum Custom Format Score can never be satisfied");
            }
        });
        Check(rules.Validate(profile));
        CheckProfile(profile);
    }

    private void Check(CustomFormatResource format)
    {
        // As CustomFormatController.
        format.Specifications ??= [];
        var rules = new InlineValidator<CustomFormatResource>();
        rules.RuleFor(c => c.Name).NotEmpty();
        rules.RuleFor(c => c.Name).Must((f, name) => !Formats.All().Any(o => o.Name == name && o.Id != f.Id)).WithMessage("Must be unique.");
        rules.RuleFor(c => c).Custom((f, context) =>
        {
            if (f.Specifications.Count == 0)
            {
                context.AddFailure("Must contain at least one Condition");
            }

            if (f.Specifications.Any(s => string.IsNullOrWhiteSpace(s?.Name)))
            {
                context.AddFailure("Condition name(s) cannot be empty or consist of only spaces");
            }

            if (f.Specifications.Any(s => s?.Fields is null))
            {
                context.AddFailure("Every condition needs its fields");
            }
        });
        Check(rules.Validate(format));
    }

    private static void Check(CustomFormat format)
    {
        foreach (var condition in format.Specifications)
        {
            Check(condition.Validate(), condition.Name);
        }
    }

    private void Check(DelayProfileResource delay)
    {
        // As DelayProfileController.
        var rules = new InlineValidator<DelayProfileResource>();
        rules.RuleFor(d => d.Tags).NotEmpty().When(d => d.Id != GlobalDelay);
        rules.RuleFor(d => d.Tags).SetValidator(new EmptyCollectionValidator<int>()).When(d => d.Id == GlobalDelay);
        rules.RuleFor(d => d.Tags).SetValidator(new DelayProfileTagInUseValidator(Delays));
        rules.RuleFor(d => d.UsenetDelay).GreaterThanOrEqualTo(0);
        rules.RuleFor(d => d.TorrentDelay).GreaterThanOrEqualTo(0);
        rules.RuleFor(d => d).Custom((d, context) =>
        {
            if (!d.EnableUsenet && !d.EnableTorrent)
            {
                context.AddFailure("Either Usenet or Torrent should be enabled");
            }
        });
        Check(rules.Validate(delay));
    }

    private static void Check(ValidationResult result, string place = null)
    {
        var errors = result.Errors.Where(e => e is not NzbDrone.Core.Validation.NzbDroneValidationFailure { IsWarning: true }).ToList();
        if (errors.Count > 0)
        {
            throw new ValidationException(place is null ? errors : errors.ConvertAll(e => new ValidationFailure($"{place}, {e.PropertyName}", e.ErrorMessage)));
        }
    }

    private void SaveDefinitions(string json)
    {
        var known = ReadDefinitions().ToDictionary(d => d.Quality.Id);
        var changed = new List<QualityDefinition>();
        var sized = new List<QualityDefinition>();
        foreach (var wanted in Read<List<SizedDefinition>>(json))
        {
            if (wanted?.Quality is null || !known.TryGetValue(wanted.Quality.Id, out var stored))
            {
                throw Invalid("Unknown quality");
            }

            var model = stored.ToModel();
            model.Title = wanted.Title;
            if (string.IsNullOrWhiteSpace(model.Title))
            {
                throw Invalid($"{stored.Quality.Name}: the title is empty");
            }

            changed.Add(model);
            if (wanted.SizesDiffer)
            {
                continue;
            }

            (model.MinSize, model.PreferredSize, model.MaxSize) = (wanted.MinSize, wanted.PreferredSize, wanted.MaxSize);
            Check(new QualityDefinitionResourceValidator().Validate(model.ToResource()), stored.Quality.Name);
            sized.Add(model);
        }

        Store(changed, sized);
    }

    private JsonNode ToNode(DelayProfile delay)
    {
        var node = JsonNode.Parse(Json(delay.ToResource())).AsObject();
        node.Remove("tags");
        node["labels"] = new JsonArray([.. Labels(delay).Select(l => (JsonNode)l)]);
        return node;
    }

    private List<string> Labels(DelayProfile delay)
        => container.Resolve<ITagRepository>().All().Where(t => delay.Tags.Contains(t.Id)).Select(t => t.Label).Order(StringComparer.Ordinal).ToList();

    private int TagId(string label)
    {
        label = label?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(label))
        {
            throw Invalid("A tag is empty");
        }

        return (container.Resolve<ITagRepository>().FindByLabel(label) ?? container.Resolve<ITagService>().Add(new Tag { Label = label })).Id;
    }

    private static string Json(object value) => STJson.ToJson(value);

    private static T Read<T>(string json)
        where T : new()
        => STJson.Deserialize<T>(json) ?? throw Invalid("Empty request");

    private static JellyfishEngineException Invalid(string message) => new(JellyfishError.InvalidRequest, message);

    /// <summary>What the engine refuses, in words that can be shown.</summary>
    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception e)
        {
            var cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            throw cause switch
            {
                ValidationException refused => Invalid(string.Join("; ", refused.Errors.Select(f => string.IsNullOrEmpty(f.PropertyName) ? f.ErrorMessage : $"{f.PropertyName}: {f.ErrorMessage}").Distinct())),
                QualityProfileInUseException => Invalid("The profile is in use"),
                ModelNotFoundException or KeyNotFoundException => new JellyfishEngineException(JellyfishError.NotFound, "Not found"),
                JsonException => Invalid("The request cannot be read"),
                ArgumentException or FormatException or OverflowException => Invalid(cause.Message),
                _ => e
            };
        }
    }

    private sealed class LabelledDelay
    {
        public List<string> Labels { get; set; }
    }

    /// <summary>In Sonarr each profile has its own sizes: when they are not the same there is no single value to show.</summary>
    private sealed class SizedDefinition : QualityDefinitionResource
    {
        public bool SizesDiffer { get; set; }
    }
}
