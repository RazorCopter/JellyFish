using System;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;

namespace Jellyfish.Engine.Radarr;

/// <summary>The import of a previous Radarr (docs/decisioni/0007): only rows added to the database.</summary>
public sealed partial class RadarrEngine
{
    public JellyfishImportState GetImportState()
    {
        var container = Running();
        return LibraryImport.State(container, container.Resolve<IMovieService>().AllMovieTmdbIds());
    }

    public bool ImportRootFolder(string path) => LibraryImport.AddRootFolder(Running(), path);

    public JellyfishImportCheck CheckDownloadClient(JellyfishImportedProvider client) => LibraryImport.CheckClient(Running(), client);

    public bool ImportDownloadClient(JellyfishImportedProvider client) => LibraryImport.AddClient(Running(), client);

    public bool ImportPathMapping(string host, JellyfishPathMapping mapping) => LibraryImport.AddMapping(Running(), host, mapping);

    public bool ImportMovie(JellyfishImportedMovie movie)
    {
        var container = Running();
        _adding.Wait();
        try
        {
            var movies = container.Resolve<IMovieRepository>();
            if (movies.FindByTmdbId(movie.TmdbId) is not null)
            {
                return false;
            }

            // The rest (images, translations, ratings) comes with the engine's daily refresh, because LastInfoSync is empty.
            var known = container.Resolve<IMovieMetadataRepository>();
            var metadata = known.FindByTmdbId(movie.TmdbId) ?? known.Insert(new MovieMetadata
            {
                TmdbId = movie.TmdbId,
                ImdbId = movie.ImdbId,
                Title = movie.Title,
                CleanTitle = movie.Title.CleanMovieTitle(),
                SortTitle = MovieTitleNormalizer.Normalize(movie.Title, movie.TmdbId),
                OriginalTitle = movie.OriginalTitle ?? movie.Title,
                CleanOriginalTitle = (movie.OriginalTitle ?? movie.Title).CleanMovieTitle(),
                OriginalLanguage = LibraryImport.ToLanguage(movie.OriginalLanguage),
                Year = movie.Year,
                Runtime = movie.Runtime,
                Status = ToStatus(movie.Status),
                InCinemas = movie.InCinemas,
                PhysicalRelease = movie.PhysicalRelease,
                DigitalRelease = movie.DigitalRelease,
                Overview = movie.Overview
            });

            // Followed only once its file is known: a movie that looks missing could be downloaded again.
            var added = movies.Insert(new Movie
            {
                MovieMetadataId = metadata.Id,
                MovieMetadata = metadata,
                Path = movie.Path,
                QualityProfileId = LibraryImport.ProfileId(container, movie.Profile),
                MinimumAvailability = ToStatus(movie.MinimumAvailability),
                Monitored = false,
                Added = movie.AddedUtc ?? DateTime.UtcNow
            });
            try
            {
                if (movie.File is { } file)
                {
                    added.MovieFileId = container.Resolve<IMediaFileRepository>().Insert(new MovieFile
                    {
                        MovieId = added.Id,
                        RelativePath = file.RelativePath,
                        Size = file.Size,
                        DateAdded = file.DateAddedUtc,
                        Quality = LibraryImport.ToQuality(file),
                        Languages = LibraryImport.ToLanguages(file),
                        SceneName = file.SceneName,
                        ReleaseGroup = file.ReleaseGroup,
                        OriginalFilePath = file.OriginalFilePath,
                        Edition = file.Edition
                    }).Id;
                }

                added.Monitored = movie.Monitored;
                movies.SetFields(added, m => m.MovieFileId, m => m.Monitored);
            }
            catch
            {
                // Only the rows just added: no file is touched. A new import can then try again.
                container.Resolve<IMediaFileRepository>().DeleteForMovies([added.Id]);
                movies.Delete(added.Id);
                throw;
            }

            return true;
        }
        finally
        {
            _adding.Release();
        }
    }

    private static MovieStatusType ToStatus(int number)
        => Enum.IsDefined((MovieStatusType)number) ? (MovieStatusType)number : MovieStatusType.Released;
}
