using CinemaFind.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CinemaFind.Data
{
    /// <summary>
    /// Idempotent seeder: every step only adds what is still missing, so it can
    /// run on an empty database AND on top of the original 6-film database.
    ///
    ///   1. genres                      (11)
    ///   2. films + film-genre links    (98 films, see SeedCatalog.cs)
    ///   3. people (directors / cast)   and film-person links
    ///   4. demo users with ratings and viewing history (80 users, see SeedDemoUsers.cs)
    ///
    /// Demo users exist only so the algorithms have enough data to work on.
    /// All of them share the password <see cref="DemoPassword"/>.
    /// </summary>
    public static class DbSeeder
    {
        public const string DemoEmailDomain = "@demo.cinemafind.local";

        public const string DemoPassword = "Demo@1234";

        public static async Task SeedAsync(ApplicationDbContext context)
        {
            await SeedGenresAsync(context);
            await SeedFilmsAsync(context);
            await SeedPeopleAsync(context);
            await SeedDemoUsersAsync(context);
        }

        // ------------------------------------------------------------ genres
        private static async Task SeedGenresAsync(ApplicationDbContext context)
        {
            var existing = new HashSet<string>(
                await context.Genres.Select(g => g.Name).ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            foreach (var name in SeedCatalog.Genres)
            {
                if (!existing.Contains(name))
                {
                    context.Genres.Add(new Genre { Name = name });
                }
            }

            await context.SaveChangesAsync();
        }

        // ------------------------------------------------------------- films
        private static async Task SeedFilmsAsync(ApplicationDbContext context)
        {
            var existingTitles = new HashSet<string>(
                await context.Films.Select(f => f.Title).ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            foreach (var seed in SeedCatalog.Films)
            {
                if (existingTitles.Contains(seed.Title))
                    continue;

                context.Films.Add(new Film
                {
                    Title = seed.Title,
                    ReleaseDate = new DateTime(seed.Year, seed.Month, seed.Day),
                    RuntimeMinutes = seed.Runtime,
                    Synopsis = seed.Synopsis
                });
            }

            await context.SaveChangesAsync();

            // ---- film <-> genre links (also completes the original 6 films) ----
            var films = await LoadFilmsByTitleAsync(context);

            var genres = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var genre in await context.Genres.ToListAsync())
                genres[genre.Name] = genre.Id;

            var links = new HashSet<(int FilmId, int GenreId)>();

            foreach (var link in await context.FilmGenres
                .Select(fg => new { fg.FilmId, fg.GenreId })
                .ToListAsync())
            {
                links.Add((link.FilmId, link.GenreId));
            }

            foreach (var seed in SeedCatalog.Films)
            {
                if (!films.TryGetValue(seed.Title, out var film))
                    continue;

                foreach (var genreName in seed.Genres)
                {
                    if (!genres.TryGetValue(genreName, out int genreId))
                        continue;

                    if (links.Add((film.Id, genreId)))
                    {
                        context.FilmGenres.Add(new FilmGenre
                        {
                            FilmId = film.Id,
                            GenreId = genreId
                        });
                    }
                }
            }

            await context.SaveChangesAsync();
        }

        // ------------------------------------------------------------ people
        private static async Task SeedPeopleAsync(ApplicationDbContext context)
        {
            var people = new Dictionary<string, Person>(StringComparer.OrdinalIgnoreCase);

            foreach (var person in await context.People.ToListAsync())
                people[person.Name] = person;

            foreach (var seed in SeedCatalog.Films)
            {
                foreach (var name in seed.Directors.Concat(seed.Cast))
                {
                    if (!people.ContainsKey(name))
                    {
                        var person = new Person { Name = name };
                        people[name] = person;
                        context.People.Add(person);
                    }
                }
            }

            await context.SaveChangesAsync();   // assigns the ids

            var films = await LoadFilmsByTitleAsync(context);

            var links = new HashSet<(int FilmId, int PersonId, string Role)>();

            foreach (var link in await context.FilmPeople
                .Select(fp => new { fp.FilmId, fp.PersonId, fp.Role })
                .ToListAsync())
            {
                links.Add((link.FilmId, link.PersonId, link.Role));
            }

            foreach (var seed in SeedCatalog.Films)
            {
                if (!films.TryGetValue(seed.Title, out var film))
                    continue;

                foreach (var name in seed.Directors)
                {
                    int personId = people[name].Id;

                    if (links.Add((film.Id, personId, "Director")))
                    {
                        context.FilmPeople.Add(new FilmPerson
                        {
                            FilmId = film.Id,
                            PersonId = personId,
                            Role = "Director"
                        });
                    }
                }

                for (int i = 0; i < seed.Cast.Length; i++)
                {
                    int personId = people[seed.Cast[i]].Id;

                    if (links.Add((film.Id, personId, "Actor")))
                    {
                        context.FilmPeople.Add(new FilmPerson
                        {
                            FilmId = film.Id,
                            PersonId = personId,
                            Role = "Actor",
                            CastOrder = i + 1
                        });
                    }
                }
            }

            await context.SaveChangesAsync();
        }

        // ------------------------------------------------------- demo users
        private static async Task SeedDemoUsersAsync(ApplicationDbContext context)
        {
            bool alreadySeeded = await context.Users
                .AnyAsync(u => u.Email != null && u.Email.EndsWith(DemoEmailDomain));

            if (alreadySeeded)
                return;

            var filmIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var film in await context.Films.AsNoTracking().ToListAsync())
                filmIds[film.Title] = film.Id;

            var hasher = new PasswordHasher<ApplicationUser>();
            string? passwordHash = null;

            var ratings = new List<UserRating>();
            var histories = new List<ViewingHistory>();

            int userIndex = 0;

            foreach (var row in SeedDemoUsers.Rows)
            {
                var parts = row.Split('|');

                if (parts.Length != 3)
                    continue;

                string displayName = parts[0];
                string email = displayName.ToLowerInvariant().Replace(' ', '.') + DemoEmailDomain;

                var user = new ApplicationUser
                {
                    Id = Guid.NewGuid().ToString(),
                    UserName = email,
                    NormalizedUserName = email.ToUpperInvariant(),
                    Email = email,
                    NormalizedEmail = email.ToUpperInvariant(),
                    EmailConfirmed = true,
                    SecurityStamp = Guid.NewGuid().ToString(),
                    ConcurrencyStamp = Guid.NewGuid().ToString(),
                    LockoutEnabled = true,
                    DisplayName = displayName
                };

                // One PBKDF2 hash is reused for every demo account (same password).
                passwordHash ??= hasher.HashPassword(user, DemoPassword);
                user.PasswordHash = passwordHash;

                context.Users.Add(user);

                var entries = parts[2].Split(';', StringSplitOptions.RemoveEmptyEntries);

                for (int e = 0; e < entries.Length; e++)
                {
                    var fields = entries[e].Split('#');

                    if (fields.Length != 3 ||
                        !filmIds.TryGetValue(fields[0], out int filmId) ||
                        !int.TryParse(fields[1], out int score) ||
                        !int.TryParse(fields[2], out int progress))
                    {
                        continue;
                    }

                    // Deterministic spread of dates over the last ~5 months.
                    var when = DateTime.UtcNow
                        .AddDays(-((userIndex * 13 + e * 7) % 150 + 1))
                        .AddMinutes(-(e * 17));

                    histories.Add(new ViewingHistory
                    {
                        UserId = user.Id,
                        FilmId = filmId,
                        ViewedAt = when,
                        Progress = progress,
                        Completed = progress == 100
                    });

                    if (score > 0)
                    {
                        ratings.Add(new UserRating
                        {
                            UserId = user.Id,
                            FilmId = filmId,
                            Score = score,
                            RatedAt = when
                        });
                    }
                }

                userIndex++;
            }

            context.UserRatings.AddRange(ratings);
            context.ViewingHistories.AddRange(histories);

            await context.SaveChangesAsync();
        }

        // ----------------------------------------------------------- helpers
        private static async Task<Dictionary<string, Film>> LoadFilmsByTitleAsync(
            ApplicationDbContext context)
        {
            var result = new Dictionary<string, Film>(StringComparer.OrdinalIgnoreCase);

            foreach (var film in await context.Films.ToListAsync())
                result[film.Title] = film;

            return result;
        }
    }
}
