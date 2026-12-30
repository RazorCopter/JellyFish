using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using FluentValidation.Results;
using Jellyfish.Contracts;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.IndexerProxies;
using NzbDrone.Core.IndexerProxies.FlareSolverr;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Definitions.Cardigann;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Profiles;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.ThingiProvider.Events;
using NzbDrone.Core.Validation;

namespace Jellyfish.Engine.Prowlarr;

/// <summary>What the administrator sees and changes of the configured indexers, and of FlareSolverr.</summary>
public sealed partial class ProwlarrEngine
{
    // FlareSolverr alone may take a minute.
    private static readonly TimeSpan TestTimeout = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<int, JellyfishSourceProblem> _problems = new();
    private readonly Lock _saving = new();

    protected override void OnLoggedError(string logger, Exception error) => SourceProblems.Observe(logger, error);

    public IReadOnlyList<JellyfishIndexerStatus> GetIndexers()
    {
        var container = Running();
        var suspended = container.Resolve<IIndexerStatusService>().GetBlockedProviders();
        var solverTags = SolverTags(container);

        // Through the repository: the factory also looks for the definitions of the trackers, not needed here.
        return container.Resolve<IIndexerRepository>().All()
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(d =>
            {
                var status = suspended.FirstOrDefault(s => s.ProviderId == d.Id);
                var problem = _problems.GetValueOrDefault(d.Id)
                    ?? (status is null ? null : new JellyfishSourceProblem("unknown", null, status.MostRecentFailure ?? DateTime.UtcNow));
                return new JellyfishIndexerStatus(d.Id, d.Name, d.Enable, status?.DisabledTill, d.Tags.Overlaps(solverTags), problem);
            })
            .ToList();
    }

    public IReadOnlyList<JellyfishSourceTemplate> GetIndexerCatalog()
    {
        var container = Running();
        return CatalogDefinitions(container)
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(d => new JellyfishSourceTemplate(
                TemplateId(d),
                d.Name,
                d.Language,
                d.Privacy switch
                {
                    IndexerPrivacy.Public => "public",
                    IndexerPrivacy.Private => "private",
                    _ => "semi-private"
                },
                d.Description))
            .ToList();
    }

    public JellyfishSourceSettings GetIndexerTemplate(string templateId, string language)
    {
        var container = Running();
        var definition = FindTemplate(container, templateId);
        return new JellyfishSourceSettings(definition.Name, true, false, true, new SourceFields(container, definition, language).Fields);
    }

    public int AddIndexer(string templateId, JellyfishSourceChanges changes, string language)
    {
        var container = Running();

        // Before the lock: the list of the definitions comes from the network, and may be slow to fail.
        var definition = FindTemplate(container, templateId);
        lock (_saving)
        {
            var name = (changes.Name ?? definition.Name).Trim();
            if (name.Length == 0)
            {
                throw SourceFields.Invalid("Name", "must not be empty");
            }

            if (container.Resolve<IIndexerRepository>().All().Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw SourceFields.Invalid("Name", "must be unique");
            }

            definition.Name = name;
            definition.Enable = changes.Enabled ?? true;
            definition.Priority = 25;
            definition.Added = DateTime.UtcNow;
            definition.AppProfileId = container.Resolve<IAppProfileService>().All().First().Id;
            definition.Tags = changes.UseFlareSolverr == true ? [SolverTag(container)] : [];

            Apply(container, definition, changes, language, validateAlways: true);

            var created = container.Resolve<IIndexerRepository>().Insert(definition);
            container.Resolve<IEventAggregator>().PublishEvent(new ProviderAddedEvent<IIndexer>(created));
            return created.Id;
        }
    }

    public JellyfishSourceSettings GetIndexer(int id, string language)
    {
        var container = Running();
        var definition = Indexer(container, id);
        var complete = Complete(container, definition);
        var wanted = SolverTags(container).Append(TagId(container, FlareSolverrTag));
        return new JellyfishSourceSettings(definition.Name, definition.Enable, definition.Tags.Overlaps(wanted), complete, new SourceFields(container, definition, language).Fields);
    }

    public void SaveIndexer(int id, JellyfishSourceChanges changes, string language)
    {
        var container = Running();
        lock (_saving)
        {
            var definition = Indexer(container, id);
            Complete(container, definition);
            if (changes.Name?.Trim() is { } name && name != definition.Name)
            {
                if (name.Length == 0)
                {
                    throw SourceFields.Invalid("Name", "must not be empty");
                }

                if (container.Resolve<IIndexerRepository>().All().Any(d => d.Id != id && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    throw SourceFields.Invalid("Name", "must be unique");
                }

                definition.Name = name;
            }

            if (changes.UseFlareSolverr is { } useSolver)
            {
                var solverTags = SolverTags(container);
                if (!useSolver)
                {
                    definition.Tags.ExceptWith(solverTags.Append(TagId(container, FlareSolverrTag)));
                }
                else if (!definition.Tags.Overlaps(solverTags))
                {
                    definition.Tags.Add(SolverTag(container));
                }
            }

            definition.Enable = changes.Enabled ?? definition.Enable;
            var changed = Apply(container, definition, changes, language);

            // Through the repository: the factory asks a Torznab indexer for its capabilities, and one that is down could not be corrected.
            container.Resolve<IIndexerRepository>().Update(definition);
            if (changed && container.Resolve<IIndexerStatusRepository>().FindByProviderId(id)?.Cookies is { Count: > 0 })
            {
                // They belong to the access of before.
                container.Resolve<IIndexerStatusService>().UpdateCookies(id, null, null);
            }

            container.Resolve<IEventAggregator>().PublishEvent(new ProviderUpdatedEvent<IIndexer>(definition));
        }
    }

    public void DeleteIndexer(int id)
    {
        var container = Running();
        lock (_saving)
        {
            Indexer(container, id);
            container.Resolve<IIndexerFactory>().Delete(id);
        }

        _problems.TryRemove(id, out _);
    }

    public void ResumeIndexer(int id)
    {
        var container = Running();
        Indexer(container, id);
        Resume(container, id);
    }

    public async Task<JellyfishSourceProblem> TestIndexerAsync(int id, CancellationToken cancellationToken)
    {
        var container = Running();
        var definition = Indexer(container, id);
        var problem = Complete(container, definition)
            ? await TestAsync(container, definition, () => container.Resolve<IIndexerFactory>().GetInstance(definition).Test(), cancellationToken).ConfigureAwait(false)
            : new JellyfishSourceProblem("definition", null, DateTime.UtcNow);

        // Not a failure for Prowlarr: trying again and again must not make the suspension longer.
        if (problem is null)
        {
            Resume(container, id);
        }
        else
        {
            _problems[id] = problem;
        }

        return problem;
    }

    public JellyfishSourceSettings GetFlareSolverr(string language)
    {
        var container = Running();
        return Solver(container) is { } definition
            ? new JellyfishSourceSettings(definition.Name, true, false, true, new SourceFields(container, definition, language).Fields)
            : null;
    }

    public void SaveFlareSolverr(JellyfishSourceChanges changes, string language)
    {
        var container = Running();
        lock (_saving)
        {
            var definition = Solver(container) ?? throw NoSolver();
            Apply(container, definition, changes, language);
            container.Resolve<IIndexerProxyFactory>().Update(definition);
        }
    }

    public void DeleteFlareSolverr()
    {
        var container = Running();
        lock (_saving)
        {
            var definition = Solver(container) ?? throw NoSolver();

            // The indexers that used it will use the next one: it gets this tag.
            var tag = TagId(container, FlareSolverrTag);
            var indexers = container.Resolve<IIndexerRepository>();
            foreach (var indexer in indexers.All().Where(d => d.Tags.Overlaps(definition.Tags) && !d.Tags.Contains(tag)))
            {
                indexer.Tags.Add(tag);
                indexers.Update(indexer);
            }

            container.Resolve<IIndexerProxyFactory>().Delete(definition.Id);
        }
    }

    public Task<JellyfishSourceProblem> TestFlareSolverrAsync(CancellationToken cancellationToken)
    {
        var container = Running();
        var definition = Solver(container) ?? throw NoSolver();
        return TestAsync(container, definition, () => container.Resolve<IIndexerProxyFactory>().GetInstance(definition).Test(), cancellationToken);
    }

    private static async Task<JellyfishSourceProblem> TestAsync(IContainer container, ProviderDefinition definition, Func<ValidationResult> test, CancellationToken cancellationToken)
    {
        var secrets = new SourceFields(container, definition, null).Secrets.ToList();
        var attempt = SourceProblems.Watch(definition);
        try
        {
            var result = await Task.Run(test, cancellationToken).WaitAsync(TestTimeout, cancellationToken).ConfigureAwait(false);
            var failures = Errors(result);
            return failures.Count == 0 ? null
                : attempt.Error is { } error ? SourceProblems.Describe(error, SolverHost(container), secrets)
                : SourceProblems.Describe(string.Join("; ", failures.Select(f => f.ErrorMessage)), secrets);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            return SourceProblems.Describe(attempt.Error ?? e, SolverHost(container), secrets);
        }
    }

    /// <summary>Remembers why an indexer failed, or that it answered.</summary>
    private void Note(IndexerDefinition definition, Exception error)
    {
        var container = Running();
        if (error is SearchFailedException)
        {
            // It was suspended and has not been asked: what is known stays.
            return;
        }

        if (error is not null)
        {
            _problems[definition.Id] = SourceProblems.Describe(error, SolverHost(container), new SourceFields(container, definition, null).Secrets);
        }
        else if (_problems.ContainsKey(definition.Id) && Suspension(container, definition.Id) is null)
        {
            _problems.TryRemove(definition.Id, out _);
        }
    }

    private void Resume(IContainer container, int id)
    {
        var statuses = container.Resolve<IIndexerStatusRepository>();
        if (statuses.FindByProviderId(id) is { } status)
        {
            status.EscalationLevel = 0;
            status.InitialFailure = null;
            status.DisabledTill = null;
            statuses.Update(status);
        }

        _problems.TryRemove(id, out _);
    }

    private static bool Apply(IContainer container, ProviderDefinition definition, JellyfishSourceChanges changes, string language, bool validateAlways = false)
    {
        var fields = new SourceFields(container, definition, language);
        var changed = changes.Values is { Count: > 0 } values && fields.Apply(values);
        if (!changed && !validateAlways)
        {
            return false;
        }

        var errors = Errors(definition.Settings.Validate());
        if (errors.Count > 0)
        {
            // Read again: the new secrets must not be told either.
            var secrets = fields.Secrets.Concat(new SourceFields(container, definition, language).Secrets).ToList();
            throw new JellyfishEngineException(
                JellyfishError.InvalidRequest,
                string.Join("; ", errors.Select(e => $"{fields.Label(e.PropertyName)}: {SourceProblems.Clean(e.ErrorMessage, secrets)}")));
        }

        return changed;
    }

    private static IEnumerable<IndexerDefinition> CatalogDefinitions(IContainer container)
        => container.Resolve<IIndexerFactory>().GetDefaultDefinitions().Where(d => d.Protocol == DownloadProtocol.Torrent);

    // One implementation may offer several entries: Torznab and the RSS feeds have some ready for known sites.
    private static string TemplateId(IndexerDefinition definition)
        => definition.Settings is CardigannSettings cardigann ? $"cardigann:{cardigann.DefinitionFile}"
            : definition.Name == definition.ImplementationName ? definition.Implementation
            : $"{definition.Implementation}:{definition.Name}";

    private static IndexerDefinition FindTemplate(IContainer container, string templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId))
        {
            throw new JellyfishEngineException(JellyfishError.NotFound, "Unknown indexer template");
        }

        var definition = CatalogDefinitions(container)
            .FirstOrDefault(d => string.Equals(TemplateId(d), templateId, StringComparison.OrdinalIgnoreCase))
            ?? throw new JellyfishEngineException(JellyfishError.NotFound, "Unknown indexer template");

        definition.ConfigContract = definition.Settings.GetType().Name;
        if (definition.Settings is IIndexerSettings settings && string.IsNullOrEmpty(settings.BaseUrl) && definition.IndexerUrls is { Length: > 0 })
        {
            settings.BaseUrl = definition.IndexerUrls[0];
        }

        if (definition.Settings is CardigannSettings cardigann)
        {
            foreach (var field in definition.ExtraFields ?? [])
            {
                if (cardigann.ExtraFieldData.ContainsKey(field.Name))
                {
                    continue;
                }

                if (field.Type == "select" && field.Options is { Count: > 0 })
                {
                    var choices = field.Options.OrderBy(o => o.Key).ToList();
                    cardigann.ExtraFieldData[field.Name] = (long)Math.Max(0, choices.FindIndex(o => o.Key == field.Default));
                }
                else if (field.Type == "checkbox")
                {
                    cardigann.ExtraFieldData[field.Name] = bool.TryParse(field.Default, out var on) && on;
                }
                else if (field.Type is "text" or "password" && field.Default is not null)
                {
                    cardigann.ExtraFieldData[field.Name] = field.Default;
                }
            }
        }

        return definition;
    }

    private static List<ValidationFailure> Errors(ValidationResult result)
        => (result?.Errors ?? []).Where(e => e is not NzbDroneValidationFailure { IsWarning: true }).ToList();

    private static IndexerDefinition Indexer(IContainer container, int id)
        => container.Resolve<IIndexerRepository>().Find(id) ?? throw new JellyfishEngineException(JellyfishError.NotFound, "Unknown indexer");

    /// <summary>Adds what the definition of the site declares. False: it is not here, and could not be downloaded.</summary>
    private static bool Complete(IContainer container, IndexerDefinition definition)
    {
        if (definition.Implementation != nameof(Cardigann))
        {
            container.Resolve<IIndexerFactory>().SetProviderCharacteristics(definition);
            return true;
        }

        try
        {
            var known = container.Resolve<IIndexerFactory>().Get(definition.Id);
            definition.ExtraFields = known.ExtraFields;
            definition.IndexerUrls = known.IndexerUrls;
            definition.LegacyUrls = known.LegacyUrls;
            definition.Capabilities = known.Capabilities;
            definition.Encoding = known.Encoding;
            return true;
        }
        catch (ModelNotFoundException)
        {
            return false;
        }
    }

    private static DateTime? Suspension(IContainer container, int id)
        => container.Resolve<IIndexerStatusService>().GetBlockedProviders().FirstOrDefault(s => s.ProviderId == id)?.DisabledTill;

    private static IndexerProxyDefinition Solver(IContainer container)
        => container.Resolve<IIndexerProxyFactory>().All().FirstOrDefault(d => d.Implementation == FlareSolverrName);

    private static JellyfishEngineException NoSolver() => new(JellyfishError.NotFound, "There is no FlareSolverr");

    private static string SolverHost(IContainer container)
        => Solver(container)?.Settings is FlareSolverrSettings settings && Uri.TryCreate(settings.Host, UriKind.Absolute, out var address) ? address.Authority : null;

    // As Prowlarr chooses them: a proxy serves the indexers that share one of its tags.
    private static HashSet<int> SolverTags(IContainer container)
        => container.Resolve<IIndexerProxyFactory>().All().Where(p => p.Implementation == FlareSolverrName).SelectMany(p => p.Tags).ToHashSet();

    /// <summary>The tag that ties an indexer to FlareSolverr: an imported one has its own.</summary>
    private static int SolverTag(IContainer container)
        => Solver(container)?.Tags.Order().Cast<int?>().FirstOrDefault() ?? TagId(container, FlareSolverrTag);
}
