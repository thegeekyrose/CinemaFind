namespace CinemaFind.Algorithms
{
    /// <summary>A frequent set of items together with its support (0..1).</summary>
    public sealed record FrequentItemset(int[] Items, double Support);

    /// <summary>
    /// Association rule  Antecedent =&gt; Consequent.
    /// Support    = P(A and C)
    /// Confidence = P(C | A)
    /// Lift       = Confidence / P(C)   (&gt; 1 means a positive association)
    /// </summary>
    public sealed record AssociationRule(
        int[] Antecedent,
        int[] Consequent,
        double Support,
        double Confidence,
        double Lift);

    public sealed record AprioriResult(
        IReadOnlyList<FrequentItemset> FrequentItemsets,
        IReadOnlyList<AssociationRule> Rules);

    /// <summary>
    /// Apriori algorithm for frequent itemset mining and association rules.
    /// Here a "transaction" is the set of film ids one user has watched.
    /// </summary>
    public static class Apriori
    {
        public static AprioriResult Run(
            IReadOnlyList<HashSet<int>> transactions,
            double minSupport,
            double minConfidence,
            int maxLength = 3)
        {
            int n = transactions.Count;
            var frequent = new Dictionary<string, FrequentItemset>();

            if (n == 0)
            {
                return new AprioriResult(
                    new List<FrequentItemset>(),
                    new List<AssociationRule>());
            }

            // ---- L1: frequent single items -------------------------------
            var counts = new Dictionary<int, int>();

            foreach (var transaction in transactions)
            {
                foreach (int item in transaction)
                {
                    counts.TryGetValue(item, out int c);
                    counts[item] = c + 1;
                }
            }

            var current = new List<int[]>();

            foreach (var pair in counts.OrderBy(p => p.Key))
            {
                double support = (double)pair.Value / n;

                if (support >= minSupport)
                {
                    var set = new[] { pair.Key };
                    current.Add(set);
                    frequent[Key(set)] = new FrequentItemset(set, support);
                }
            }

            // ---- L2, L3, ... : join + prune + count ---------------------
            int k = 1;

            while (current.Count > 0 && k < maxLength)
            {
                var currentKeys = new HashSet<string>();
                foreach (var set in current)
                    currentKeys.Add(Key(set));

                var candidates = new Dictionary<string, int[]>();

                for (int a = 0; a < current.Count; a++)
                {
                    for (int b = a + 1; b < current.Count; b++)
                    {
                        var union = current[a]
                            .Union(current[b])
                            .OrderBy(x => x)
                            .ToArray();

                        if (union.Length != k + 1)
                            continue;

                        string key = Key(union);

                        if (candidates.ContainsKey(key))
                            continue;

                        // Prune: every k-subset must itself be frequent.
                        bool allSubsetsFrequent = true;

                        for (int skip = 0; skip < union.Length; skip++)
                        {
                            var subset = new List<int>();

                            for (int idx = 0; idx < union.Length; idx++)
                            {
                                if (idx != skip)
                                    subset.Add(union[idx]);
                            }

                            if (!currentKeys.Contains(Key(subset)))
                            {
                                allSubsetsFrequent = false;
                                break;
                            }
                        }

                        if (allSubsetsFrequent)
                            candidates[key] = union;
                    }
                }

                var next = new List<int[]>();

                foreach (var candidate in candidates.Values)
                {
                    int count = 0;

                    foreach (var transaction in transactions)
                    {
                        if (ContainsAll(transaction, candidate))
                            count++;
                    }

                    double support = (double)count / n;

                    if (support >= minSupport)
                    {
                        next.Add(candidate);
                        frequent[Key(candidate)] =
                            new FrequentItemset(candidate, support);
                    }
                }

                current = next;
                k++;
            }

            // ---- Rule generation ----------------------------------------
            var rules = new List<AssociationRule>();

            foreach (var itemset in frequent.Values)
            {
                int m = itemset.Items.Length;

                if (m < 2)
                    continue;

                // Every non-empty proper subset is a possible antecedent.
                for (int mask = 1; mask < (1 << m) - 1; mask++)
                {
                    var antecedent = new List<int>();
                    var consequent = new List<int>();

                    for (int bit = 0; bit < m; bit++)
                    {
                        if ((mask & (1 << bit)) != 0)
                            antecedent.Add(itemset.Items[bit]);
                        else
                            consequent.Add(itemset.Items[bit]);
                    }

                    double antecedentSupport = frequent[Key(antecedent)].Support;
                    double consequentSupport = frequent[Key(consequent)].Support;
                    double confidence = itemset.Support / antecedentSupport;

                    if (confidence >= minConfidence)
                    {
                        rules.Add(new AssociationRule(
                            antecedent.ToArray(),
                            consequent.ToArray(),
                            itemset.Support,
                            confidence,
                            confidence / consequentSupport));
                    }
                }
            }

            rules.Sort((x, y) =>
            {
                int byLift = y.Lift.CompareTo(x.Lift);
                return byLift != 0 ? byLift : y.Confidence.CompareTo(x.Confidence);
            });

            return new AprioriResult(frequent.Values.ToList(), rules);
        }

        private static bool ContainsAll(HashSet<int> transaction, int[] items)
        {
            foreach (int item in items)
            {
                if (!transaction.Contains(item))
                    return false;
            }

            return true;
        }

        private static string Key(IEnumerable<int> items)
        {
            return string.Join(",", items.OrderBy(x => x));
        }
    }
}
