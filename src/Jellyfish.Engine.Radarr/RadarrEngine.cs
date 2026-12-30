using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Profiles.Qualities;

namespace Jellyfish.Engine.Radarr;

public sealed partial class RadarrEngine : ArrEngineBase, IMovieEngine
{
    public override string Name => "Radarr";

    protected override string CoreAssembly => "Radarr.Core";

    protected override void Register(IContainer container, EngineOptions options)
    {
        container.RegisterInstance<IHandle<MovieFileImportedEvent>>(new MediaListener(options.MediaChanged), ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);

        // The internal tracker is one more indexer of Radarr, defined here in the adapter.
        container.RegisterInstance(new TrackerAccess(options.Tracker));
        container.RegisterMany([typeof(IIndexer), typeof(TrackerIndexer)], typeof(TrackerIndexer), Reuse.Transient, ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);

        TestCloud.Register(container);
    }

    protected override void Started(IContainer container) => CompleteIndexer(container);

    public ILibrarySettings Settings => new LibrarySettings(Running());

    public IReadOnlyList<JellyfishMovie> GetMovies()
        => Running().Resolve<IMovieService>().GetAllMovies().Select(ToInfo).ToList();

    public JellyfishMovie AddMovie(JellyfishMovieDraft draft)
    {
        var container = Running();
        var metadata = new MovieMetadata
        {
            TmdbId = draft.TmdbId,
            Title = draft.Title,
            CleanTitle = draft.Title.CleanMovieTitle(),
            SortTitle = draft.Title.ToLowerInvariant(),
            Year = draft.Year,
            Runtime = draft.Runtime,
            Status = MovieStatusType.Released
        };
        container.Resolve<IMovieMetadataService>().Upsert(metadata);

        var movie = container.Resolve<IMovieService>().AddMovie(new Movie
        {
            MovieMetadataId = metadata.Id,
            MovieMetadata = metadata,
            Path = draft.Path,
            QualityProfileId = LibrarySettings.Default(container).Id,
            MinimumAvailability = MovieStatusType.Released,
            Monitored = draft.Monitored,
            Added = DateTime.UtcNow
        });

        return ToInfo(movie);
    }

    private static JellyfishMovie ToInfo(Movie movie)
    {
        var metadata = movie.MovieMetadata.Value;
        var file = movie.MovieFileId > 0 ? movie.MovieFile : null;
        return new JellyfishMovie(
            movie.Id,
            metadata.TmdbId,
            metadata.Title,
            metadata.Year,
            movie.Path,
            movie.Monitored,
            file is null ? null : Path.Combine(movie.Path, file.RelativePath));
    }
}
