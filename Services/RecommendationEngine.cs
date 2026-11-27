using CinemaFind.Algorithms;

namespace CinemaFind.Services
{
    /// <summary>Relative importance of the three algorithms in the final score.</summary>
    public sealed record RecommendationWeights(double Id3, double Apriori, double Cluster);

    /// <summary>
    /// All tunable parameters of the recommender. The defaults were calibrated
    /// on the demo data set (see tools/ folder) with a hold-out evaluation.
    /// </summary>
    public sealed record RecommendationSettings
    {
        /// <summary>A rating &gt;= this value means "the user liked the film" (scale 1-10).</summary>
        public int LikeThreshold { get; init; } = 7;

        // DBSCAN (users are clustered by their genre-preference vector)
        public double Eps { get; init; } = 0.07;
        public int MinPts { get; init; } = 4;

        // Apriori (transactions = films watched by one user)
        public double MinSupport { get; init; } = 0.12;
        public double MinConfidence { get; init; } = 0.60;
        public double MinLift { get; init; } = 1.5;
        public int MaxItemsetLength { get; init; } = 3;

        // ID3 (one tree per user, trained on that user's own ratings)
        public int TreeMaxDepth { get; init; } = 4;
        public int TreeMinSamples { get; init; } = 4;
        public int MinRatingsForTree { get; init; } = 6;

        public RecommendationWeights Weights { get; init; } = new(0.45, 0.30, 0.25);
    }

    public sealed class EngineFilm
    {
        public int Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public int Year { get; init; }
        public int Runtime { get; init; }
        public IReadOnlyList<string> Genres { get; init; } = new List<string>();
    }

    /// <summary>In-memory snapshot of the data the engine works on (no EF types).</summary>
    public sealed class RecommendationData
    {
        public Dictionary<int, EngineFilm> Films { get; } = new();

        /// <summary>userId -> (filmId -> score 1..10)</summary>
        public Dictionary<string, Dictionary<int, int>> Ratings { get; } = new();

        /// <summary>userId -> films with a viewing-history row</summary>
        public Dictionary<string, HashSet<int>> Viewed { get; } = new();

        /// <summary>userId -> films watched to the end</summary>
        public Dictionary<string, HashSet<int>> Completed { get; } = new();

        public List<string> UserIds()
        {
            var ids = new HashSet<string>(Ratings.Keys);
            ids.UnionWith(Viewed.Keys);
            ids.UnionWith(Completed.Keys);

            var list = ids.ToList();
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        public IReadOnlyDictionary<int, int> RatingsOf(string userId)
        {
            return Ratings.TryGetValue(userId, out var ratings)
                ? ratings
                : new Dictionary<int, int>();
        }

        public HashSet<int> ViewedOf(string userId)
        {
            return Viewed.TryGetValue(userId, out var set) ? set : new HashSet<int>();
        }

        public HashSet<int> CompletedOf(string userId)
        {
            return Completed.TryGetValue(userId, out var set) ? set : new HashSet<int>();
        }

        public RecommendationData Clone()
        {
            var copy = new RecommendationData();

            foreach (var pair in Films)
                copy.Films[pair.Key] = pair.Value;

            foreach (var pair in Ratings)
                copy.Ratings[pair.Key] = new Dictionary<int, int>(pair.Value);

            foreach (var pair in Viewed)
                copy.Viewed[pair.Key] = new HashSet<int>(pair.Value);

            foreach (var pair in Completed)
                copy.Completed[pair.Key] = new HashSet<int>(pair.Value);

            return copy;
        }
    }

    public sealed class RecommendationCandidate
    {
        public int FilmId { get; init; }
        public double Score { get; init; }

        /// <summary>P(user likes the film) according to the user's ID3 tree (0.5 if no tree).</summary>
        public double Id3Probability { get; init; }

        /// <summary>Best Apriori rule confidence supporting this film (0 if none).</summary>
        public double AprioriConfidence { get; init; }

        /// <summary>Share of the user's DBSCAN cluster peers who liked the film (0 if none).</summary>
        public double ClusterShare { get; init; }

        public AssociationRule? Rule { get; init; }

        public bool FromPopularity { get; init; }

        public bool HasTree { get; init; }

        public IReadOnlyList<string> DecisionPath { get; init; } = new List<string>();
    }

    /// <summary>
    /// The hybrid recommender:
    ///   1. DBSCAN clusters users with similar taste   -> films liked by the cluster
    ///   2. Apriori finds films watched together       -> films implied by the user's history
    ///   3. The union forms the CANDIDATE list
    ///   4. ID3 (one tree per user) classifies each candidate as like / not like
    ///   5. Final score = w1*ID3 + w2*Apriori + w3*Cluster
    /// The engine is pure C# (no database access) so it can be tested in isolation.
    /// </summary>
    public sealed class RecommendationEngine
    {
        private readonly RecommendationData _data;
        private readonly RecommendationSettings _cfg;

        private readonly List<string> _users;
        private readonly List<string> _genres;
        private readonly Dictionary<string, double> _genreShare = new();

        private readonly Dictionary<string, int> _label = new();
        private readonly Dictionary<int, List<string>> _clusters = new();
        private int _clusterableUsers;

        private readonly Dictionary<int, int> _interactionCount = new();
        private readonly Dictionary<int, string> _popularityBand = new();

        private readonly Dictionary<string, Id3DecisionTree?> _trees = new();
        private readonly object _treeLock = new();

        public IReadOnlyList<AssociationRule> Rules { get; private set; } = new List<AssociationRule>();

        public int FrequentItemsetCount { get; private set; }

        public RecommendationSettings Settings => _cfg;

        public RecommendationEngine(RecommendationData data, RecommendationSettings settings)
        {
            _data = data;
            _cfg = settings;
            _users = data.UserIds();

            _genres = data.Films.Values
                .SelectMany(f => f.Genres)
                .Distinct()
                .OrderBy(g => g, StringComparer.Ordinal)
                .ToList();

            Fit();
        }

        // =============================================================== fit
        private void Fit()
        {
            // Share of each genre in the catalogue (used to normalise the vectors,
            // so that very common genres such as Drama do not dominate).
            var totals = new Dictionary<string, int>();

            foreach (var film in _data.Films.Values)
            {
                foreach (var genre in film.Genres)
                {
                    totals.TryGetValue(genre, out int c);
                    totals[genre] = c + 1;
                }
            }

            double totalGenreLinks = Math.Max(1, totals.Values.Sum());

            foreach (var genre in _genres)
            {
                totals.TryGetValue(genre, out int c);
                _genreShare[genre] = Math.Max(1, c) / totalGenreLinks;
            }

            // ---- DBSCAN on users ------------------------------------------
            var clusterable = new List<string>();
            var vectors = new List<double[]>();

            foreach (var user in _users)
            {
                _label[user] = Dbscan.Noise;

                var ratings = _data.RatingsOf(user);
                int unrated = _data.CompletedOf(user).Count(f => !ratings.ContainsKey(f));

                if (ratings.Count + unrated < 3)
                    continue;

                var vector = BuildVector(user);

                if (vector.Sum() <= 0)
                    continue;

                clusterable.Add(user);
                vectors.Add(vector);
            }

            _clusterableUsers = clusterable.Count;

            var labels = Dbscan.Cluster(vectors, _cfg.Eps, _cfg.MinPts, Dbscan.CosineDistance);

            for (int i = 0; i < clusterable.Count; i++)
            {
                _label[clusterable[i]] = labels[i];

                if (labels[i] == Dbscan.Noise)
                    continue;

                if (!_clusters.TryGetValue(labels[i], out var members))
                {
                    members = new List<string>();
                    _clusters[labels[i]] = members;
                }

                members.Add(clusterable[i]);
            }

            // ---- popularity bands (feature for ID3 + cold-start fallback) --
            foreach (var user in _users)
            {
                foreach (int filmId in SeenFilms(user))
                {
                    _interactionCount.TryGetValue(filmId, out int c);
                    _interactionCount[filmId] = c + 1;
                }
            }

            var ranked = _data.Films.Keys
                .OrderBy(id => InteractionCount(id))
                .ThenBy(id => id)
                .ToList();

            for (int i = 0; i < ranked.Count; i++)
            {
                _popularityBand[ranked[i]] =
                    i < ranked.Count / 3.0 ? "low" :
                    i < 2.0 * ranked.Count / 3.0 ? "medium" : "high";
            }

            // ---- Apriori on viewing histories -----------------------------
            var transactions = new List<HashSet<int>>();

            foreach (var user in _users)
            {
                var seen = SeenFilms(user);

                if (seen.Count > 0)
                    transactions.Add(seen);
            }

            var result = Apriori.Run(
                transactions,
                _cfg.MinSupport,
                _cfg.MinConfidence,
                _cfg.MaxItemsetLength);

            FrequentItemsetCount = result.FrequentItemsets.Count;
            Rules = result.Rules.Where(r => r.Lift >= _cfg.MinLift).ToList();
        }

        private int InteractionCount(int filmId)
        {
            _interactionCount.TryGetValue(filmId, out int c);
            return c;
        }

        // ============================================================ features
        private Dictionary<string, double> GenreWeights(string user)
        {
            var weights = new Dictionary<string, double>();

            foreach (var genre in _genres)
                weights[genre] = 0.0;

            var ratings = _data.RatingsOf(user);

            // Explicit signal: ratings above 5 count towards the film's genres.
            foreach (var pair in ratings)
            {
                if (!_data.Films.TryGetValue(pair.Key, out var film))
                    continue;

                double add = Math.Max(0, pair.Value - 5);

                if (add <= 0)
                    continue;

                foreach (var genre in film.Genres)
                    weights[genre] += add;
            }

            // Implicit signal: films watched to the end but never rated.
            foreach (int filmId in _data.CompletedOf(user))
            {
                if (ratings.ContainsKey(filmId))
                    continue;

                if (!_data.Films.TryGetValue(filmId, out var film))
                    continue;

                foreach (var genre in film.Genres)
                    weights[genre] += 1.5;
            }

            return weights;
        }

        private double[] BuildVector(string user)
        {
            var weights = GenreWeights(user);
            double total = weights.Values.Sum();
            var vector = new double[_genres.Count];

            if (total <= 0)
                return vector;

            for (int i = 0; i < vector.Length; i++)
            {
                string genre = _genres[i];
                vector[i] = weights[genre] / total / _genreShare[genre];
            }

            return vector;
        }

        /// <summary>Categorical description of a film, the attributes ID3 splits on.</summary>
        public Dictionary<string, string> FilmFeatures(int filmId)
        {
            var film = _data.Films[filmId];
            var features = new Dictionary<string, string>();

            foreach (var genre in _genres)
                features["genre:" + genre] = film.Genres.Contains(genre) ? "yes" : "no";

            features["era"] =
                film.Year < 1990 ? "pre-1990" :
                film.Year < 2000 ? "1990s" :
                film.Year < 2010 ? "2000s" : "2010+";

            features["length"] =
                film.Runtime < 100 ? "short" :
                film.Runtime <= 140 ? "medium" : "long";

            features["popularity"] =
                _popularityBand.TryGetValue(filmId, out var band) ? band : "low";

            return features;
        }

        // ============================================================ queries
        /// <summary>Films the user has rated or has a viewing-history row for.</summary>
        public HashSet<int> SeenFilms(string user)
        {
            var seen = new HashSet<int>(_data.ViewedOf(user));

            foreach (int filmId in _data.RatingsOf(user).Keys)
                seen.Add(filmId);

            return seen;
        }

        public int ClusterOf(string user)
        {
            return _label.TryGetValue(user, out int label) ? label : Dbscan.Noise;
        }

        public IReadOnlyList<int> ClusterIds()
        {
            return _clusters.Keys.OrderBy(k => k).ToList();
        }

        public int ClusterSize(int clusterId)
        {
            return _clusters.TryGetValue(clusterId, out var members) ? members.Count : 0;
        }

        public int ClusterableUserCount => _clusterableUsers;

        public int NoiseUserCount => _clusterableUsers - _clusters.Values.Sum(m => m.Count);

        public int TotalUserCount => _users.Count;

        /// <summary>The genres that are most over-represented among a cluster's members.</summary>
        public List<string> ClusterTopGenres(int clusterId, int take)
        {
            if (!_clusters.TryGetValue(clusterId, out var members))
                return new List<string>();

            var sums = new double[_genres.Count];

            foreach (var member in members)
            {
                var vector = BuildVector(member);

                for (int i = 0; i < sums.Length; i++)
                    sums[i] += vector[i];
            }

            return Enumerable.Range(0, _genres.Count)
                .Where(i => sums[i] > 0)
                .OrderByDescending(i => sums[i])
                .Take(take)
                .Select(i => _genres[i])
                .ToList();
        }

        /// <summary>The genres the user rated highest overall.</summary>
        public List<string> UserTopGenres(string user, int take)
        {
            return GenreWeights(user)
                .Where(p => p.Value > 0)
                .OrderByDescending(p => p.Value)
                .ThenBy(p => p.Key, StringComparer.Ordinal)
                .Take(take)
                .Select(p => p.Key)
                .ToList();
        }

        /// <summary>The user's personal ID3 tree, or null if there is not enough data.</summary>
        public Id3DecisionTree? GetTree(string user)
        {
            lock (_treeLock)
            {
                if (_trees.TryGetValue(user, out var cached))
                    return cached;

                var rows = new List<IReadOnlyDictionary<string, string>>();
                var labels = new List<bool>();

                foreach (var pair in _data.RatingsOf(user).OrderBy(p => p.Key))
                {
                    if (!_data.Films.ContainsKey(pair.Key))
                        continue;

                    rows.Add(FilmFeatures(pair.Key));
                    labels.Add(pair.Value >= _cfg.LikeThreshold);
                }

                Id3DecisionTree? tree = null;

                if (rows.Count >= _cfg.MinRatingsForTree && labels.Distinct().Count() > 1)
                {
                    tree = new Id3DecisionTree(_cfg.TreeMaxDepth, _cfg.TreeMinSamples)
                        .Fit(rows, labels);
                }

                _trees[user] = tree;
                return tree;
            }
        }

        // ========================================================= recommend
        private sealed class UserContext
        {
            public HashSet<int> Seen { get; set; } = new();
            public List<string> Peers { get; set; } = new();
            public Dictionary<int, int> PeerLikes { get; } = new();
            public Dictionary<int, AssociationRule> BestRules { get; } = new();
            public Id3DecisionTree? Tree { get; set; }
        }

        private UserContext BuildContext(string user)
        {
            var ctx = new UserContext { Seen = SeenFilms(user) };

            // (1) DBSCAN: films liked by the other members of the user's cluster.
            int cluster = ClusterOf(user);

            if (cluster != Dbscan.Noise && _clusters.TryGetValue(cluster, out var members))
                ctx.Peers = members.Where(p => p != user).ToList();

            foreach (var peer in ctx.Peers)
            {
                foreach (var pair in _data.RatingsOf(peer))
                {
                    if (pair.Value < _cfg.LikeThreshold)
                        continue;

                    ctx.PeerLikes.TryGetValue(pair.Key, out int c);
                    ctx.PeerLikes[pair.Key] = c + 1;
                }
            }

            // (2) Apriori: rules whose antecedent is contained in the user's history.
            foreach (var rule in Rules)
            {
                if (!rule.Antecedent.All(a => ctx.Seen.Contains(a)))
                    continue;

                foreach (int filmId in rule.Consequent)
                {
                    if (ctx.Seen.Contains(filmId))
                        continue;

                    if (!ctx.BestRules.TryGetValue(filmId, out var current) ||
                        rule.Confidence > current.Confidence)
                    {
                        ctx.BestRules[filmId] = rule;
                    }
                }
            }

            ctx.Tree = GetTree(user);

            return ctx;
        }

        private RecommendationCandidate ScoreCandidate(
            UserContext ctx,
            int filmId,
            RecommendationWeights weights,
            bool fromPopularity)
        {
            double cluster = 0;

            if (ctx.Peers.Count > 0 && ctx.PeerLikes.TryGetValue(filmId, out int likes))
                cluster = (double)likes / ctx.Peers.Count;

            ctx.BestRules.TryGetValue(filmId, out var rule);
            double apriori = rule != null ? rule.Confidence : 0.0;

            var features = FilmFeatures(filmId);

            // (3) ID3: probability that THIS user likes the candidate.
            double probability = ctx.Tree != null
                ? ctx.Tree.PredictProbability(features)
                : 0.5;

            double score =
                weights.Id3 * probability +
                weights.Apriori * apriori +
                weights.Cluster * cluster;

            return new RecommendationCandidate
            {
                FilmId = filmId,
                Score = score,
                Id3Probability = probability,
                AprioriConfidence = apriori,
                ClusterShare = cluster,
                Rule = rule,
                FromPopularity = fromPopularity && apriori <= 0 && cluster <= 0,
                HasTree = ctx.Tree != null,
                DecisionPath = ctx.Tree != null
                    ? ctx.Tree.Explain(features)
                    : new List<string>()
            };
        }

        /// <summary>Top-N recommendations for a user.</summary>
        public List<RecommendationCandidate> Recommend(
            string userId,
            int count,
            RecommendationWeights? weights = null)
        {
            if (count <= 0)
                return new List<RecommendationCandidate>();

            var w = weights ?? _cfg.Weights;
            var ctx = BuildContext(userId);

            // Candidate pool = cluster favourites + Apriori consequents.
            var pool = new HashSet<int>();

            foreach (int filmId in ctx.PeerLikes.Keys)
            {
                if (!ctx.Seen.Contains(filmId) && _data.Films.ContainsKey(filmId))
                    pool.Add(filmId);
            }

            foreach (int filmId in ctx.BestRules.Keys)
            {
                if (_data.Films.ContainsKey(filmId))
                    pool.Add(filmId);
            }

            // Cold start / small pool: top up with the most popular unseen films.
            var popularFill = new HashSet<int>();

            if (pool.Count < count)
            {
                var byPopularity = _data.Films.Keys
                    .OrderByDescending(id => InteractionCount(id))
                    .ThenBy(id => id);

                foreach (int filmId in byPopularity)
                {
                    if (ctx.Seen.Contains(filmId) || pool.Contains(filmId))
                        continue;

                    pool.Add(filmId);
                    popularFill.Add(filmId);

                    if (pool.Count >= count * 2)
                        break;
                }
            }

            return pool
                .Select(id => ScoreCandidate(ctx, id, w, popularFill.Contains(id)))
                .OrderByDescending(c => c.Score)
                .ThenBy(c => c.FilmId)
                .Take(count)
                .ToList();
        }

        /// <summary>Score a single, not yet seen film for a user (null if seen/unknown).</summary>
        public RecommendationCandidate? ScoreFilm(string userId, int filmId)
        {
            if (!_data.Films.ContainsKey(filmId))
                return null;

            var ctx = BuildContext(userId);

            if (ctx.Seen.Contains(filmId))
                return null;

            return ScoreCandidate(ctx, filmId, _cfg.Weights, false);
        }

        /// <summary>The most watched films the user has not seen (evaluation baseline).</summary>
        public List<int> PopularUnseen(string userId, int count)
        {
            var seen = SeenFilms(userId);

            return _data.Films.Keys
                .Where(id => !seen.Contains(id))
                .OrderByDescending(id => InteractionCount(id))
                .ThenBy(id => id)
                .Take(count)
                .ToList();
        }
    }

    // ================================================================ evaluation
    public sealed record EvaluationRow(string Label, int Hits, double Recall);

    public sealed record EvaluationResult(
        int K,
        int Users,
        int HiddenLiked,
        int BaselineHits,
        double BaselineRecall,
        IReadOnlyList<EvaluationRow> Rows);

    /// <summary>
    /// Hold-out evaluation: 25% of every user's liked films are hidden, the
    /// engine is trained on the remainder, and we measure how many of the hidden
    /// films appear in the top-K list (recall@K), compared with the simple
    /// "most popular unseen films" baseline.
    /// </summary>
    public static class RecommendationEvaluator
    {
        public static EvaluationResult Run(
            RecommendationData data,
            RecommendationSettings settings,
            int k = 10,
            int seed = 7)
        {
            var random = new Random(seed);
            var train = data.Clone();
            var hidden = new Dictionary<string, HashSet<int>>();

            foreach (var user in data.UserIds())
            {
                var liked = data.RatingsOf(user)
                    .Where(p => p.Value >= settings.LikeThreshold)
                    .Select(p => p.Key)
                    .OrderBy(id => id)
                    .ToList();

                if (liked.Count < 4)
                    continue;

                int take = Math.Max(1, liked.Count / 4);

                for (int i = 0; i < take; i++)
                {
                    int j = random.Next(i, liked.Count);
                    (liked[i], liked[j]) = (liked[j], liked[i]);
                }

                var hiddenSet = new HashSet<int>(liked.Take(take));
                hidden[user] = hiddenSet;

                foreach (int filmId in hiddenSet)
                {
                    train.Ratings[user].Remove(filmId);

                    if (train.Viewed.TryGetValue(user, out var viewed))
                        viewed.Remove(filmId);

                    if (train.Completed.TryGetValue(user, out var completed))
                        completed.Remove(filmId);
                }
            }

            var engine = new RecommendationEngine(train, settings);

            int totalHidden = hidden.Values.Sum(h => h.Count);

            int baselineHits = 0;

            foreach (var pair in hidden)
            {
                var popular = engine.PopularUnseen(pair.Key, k);
                baselineHits += popular.Count(id => pair.Value.Contains(id));
            }

            var variants = new List<(string Label, RecommendationWeights Weights)>
            {
                ("ID3 only", new RecommendationWeights(1, 0, 0)),
                ("Apriori only", new RecommendationWeights(0, 1, 0)),
                ("DBSCAN only", new RecommendationWeights(0, 0, 1)),
                ("Hybrid (all three)", settings.Weights)
            };

            var rows = new List<EvaluationRow>();

            foreach (var variant in variants)
            {
                int hits = 0;

                foreach (var pair in hidden)
                {
                    var recommended = engine.Recommend(pair.Key, k, variant.Weights);
                    hits += recommended.Count(c => pair.Value.Contains(c.FilmId));
                }

                rows.Add(new EvaluationRow(
                    variant.Label,
                    hits,
                    totalHidden > 0 ? (double)hits / totalHidden : 0.0));
            }

            return new EvaluationResult(
                k,
                hidden.Count,
                totalHidden,
                baselineHits,
                totalHidden > 0 ? (double)baselineHits / totalHidden : 0.0,
                rows);
        }
    }
}
