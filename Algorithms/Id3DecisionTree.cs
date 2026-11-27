using System.Globalization;
using System.Text;

namespace CinemaFind.Algorithms
{
    public sealed class Id3Node
    {
        public bool IsLeaf { get; init; }

        /// <summary>Attribute tested at this node (null for leaves).</summary>
        public string? Feature { get; init; }

        /// <summary>Information gain obtained by splitting on <see cref="Feature"/>.</summary>
        public double Gain { get; init; }

        /// <summary>Majority class: true = "user likes it".</summary>
        public bool Label { get; init; }

        /// <summary>P(likes), Laplace-smoothed.</summary>
        public double Probability { get; init; }

        public int Samples { get; init; }

        /// <summary>Fallback leaf used when an unseen attribute value shows up.</summary>
        public Id3Node? Default { get; init; }

        public Dictionary<string, Id3Node> Children { get; } = new();
    }

    /// <summary>
    /// ID3 decision tree for categorical attributes and a binary class.
    /// At every node the attribute with the highest information gain
    /// (entropy reduction) is chosen. Implemented from scratch.
    /// </summary>
    public sealed class Id3DecisionTree
    {
        private readonly int _maxDepth;
        private readonly int _minSamples;

        public Id3Node? Root { get; private set; }

        public Id3DecisionTree(int maxDepth = 4, int minSamples = 4)
        {
            _maxDepth = maxDepth;
            _minSamples = minSamples;
        }

        public Id3DecisionTree Fit(
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
            IReadOnlyList<bool> labels)
        {
            if (rows.Count == 0 || rows.Count != labels.Count)
                throw new ArgumentException("Rows and labels must be non-empty and of equal length.");

            var features = rows[0].Keys
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            var all = Enumerable.Range(0, rows.Count).ToList();

            Root = Build(all, rows, labels, features, 0);

            return this;
        }

        public double PredictProbability(IReadOnlyDictionary<string, string> row)
        {
            return Walk(row).Probability;
        }

        /// <summary>The attribute tests followed for this row, as "feature=value".</summary>
        public List<string> Explain(IReadOnlyDictionary<string, string> row)
        {
            var path = new List<string>();

            if (Root == null)
                return path;

            var node = Root;

            while (!node.IsLeaf)
            {
                string feature = node.Feature!;

                if (row.TryGetValue(feature, out var value))
                {
                    path.Add(feature + "=" + value);

                    if (node.Children.TryGetValue(value, out var child))
                    {
                        node = child;
                        continue;
                    }
                }

                break;
            }

            return path;
        }

        private Id3Node Walk(IReadOnlyDictionary<string, string> row)
        {
            var node = Root ?? throw new InvalidOperationException("Tree has not been trained.");

            while (!node.IsLeaf)
            {
                if (node.Feature != null &&
                    row.TryGetValue(node.Feature, out var value) &&
                    node.Children.TryGetValue(value, out var child))
                {
                    node = child;
                }
                else
                {
                    return node.Default ?? node;
                }
            }

            return node;
        }

        // ------------------------------------------------------------ build
        private Id3Node Build(
            List<int> idx,
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
            IReadOnlyList<bool> labels,
            List<string> features,
            int depth)
        {
            int positives = idx.Count(i => labels[i]);
            int negatives = idx.Count - positives;

            bool pure = positives == 0 || negatives == 0;

            if (pure || features.Count == 0 || depth >= _maxDepth || idx.Count < _minSamples)
                return Leaf(positives, negatives);

            string? best = null;
            double bestGain = double.MinValue;

            foreach (var feature in features)
            {
                double gain = InformationGain(idx, rows, labels, feature);

                if (gain > bestGain + 1e-12)
                {
                    bestGain = gain;
                    best = feature;
                }
            }

            if (best == null || bestGain <= 1e-9)
                return Leaf(positives, negatives);

            var fallback = Leaf(positives, negatives);

            var node = new Id3Node
            {
                IsLeaf = false,
                Feature = best,
                Gain = bestGain,
                Label = fallback.Label,
                Probability = fallback.Probability,
                Samples = idx.Count,
                Default = fallback
            };

            var remaining = features.Where(f => f != best).ToList();

            var groups = idx
                .GroupBy(i => rows[i][best])
                .OrderBy(g => g.Key, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                node.Children[group.Key] =
                    Build(group.ToList(), rows, labels, remaining, depth + 1);
            }

            return node;
        }

        private static Id3Node Leaf(int positives, int negatives)
        {
            int total = positives + negatives;

            return new Id3Node
            {
                IsLeaf = true,
                Label = positives >= negatives,
                Probability = (positives + 1.0) / (total + 2.0),   // Laplace smoothing
                Samples = total
            };
        }

        private static double Entropy(int positives, int negatives)
        {
            int total = positives + negatives;

            if (total == 0 || positives == 0 || negatives == 0)
                return 0.0;

            double p = (double)positives / total;
            double q = (double)negatives / total;

            return -(p * Math.Log2(p) + q * Math.Log2(q));
        }

        private static double InformationGain(
            List<int> idx,
            IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
            IReadOnlyList<bool> labels,
            string feature)
        {
            int positives = idx.Count(i => labels[i]);
            double parentEntropy = Entropy(positives, idx.Count - positives);

            double remainder = 0.0;

            foreach (var group in idx.GroupBy(i => rows[i][feature]))
            {
                int groupPositives = group.Count(i => labels[i]);
                int groupSize = group.Count();

                remainder += (double)groupSize / idx.Count *
                             Entropy(groupPositives, groupSize - groupPositives);
            }

            return parentEntropy - remainder;
        }

        // ------------------------------------------------------------- dump
        /// <summary>Human readable, indented text representation of the tree.</summary>
        public string ToText(Func<string, string, string>? describe = null)
        {
            var sb = new StringBuilder();
            describe ??= (feature, value) => feature + " = " + value;

            if (Root != null)
                Write(sb, Root, 0, describe);

            return sb.ToString();
        }

        private static void Write(
            StringBuilder sb,
            Id3Node node,
            int depth,
            Func<string, string, string> describe)
        {
            string pad = new string(' ', depth * 4);

            if (node.IsLeaf)
            {
                sb.Append(pad)
                  .Append("-> ")
                  .Append(node.Label ? "LIKES" : "SKIPS")
                  .Append(" (p=")
                  .Append(node.Probability.ToString("0.00", CultureInfo.InvariantCulture))
                  .Append(", n=")
                  .Append(node.Samples)
                  .AppendLine(")");

                return;
            }

            foreach (var pair in node.Children)
            {
                sb.Append(pad)
                  .Append("if ")
                  .Append(describe(node.Feature!, pair.Key))
                  .Append("   [gain ")
                  .Append(node.Gain.ToString("0.000", CultureInfo.InvariantCulture))
                  .AppendLine("]");

                Write(sb, pair.Value, depth + 1, describe);
            }
        }
    }
}
