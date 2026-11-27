namespace CinemaFind.Algorithms
{
    /// <summary>
    /// DBSCAN (Density-Based Spatial Clustering of Applications with Noise).
    /// Groups points that are densely packed together and marks isolated
    /// points as noise. Implemented from scratch (no external libraries).
    ///
    /// eps    - neighbourhood radius
    /// minPts - minimum number of points (including the point itself) inside
    ///          the radius for a point to be a "core" point.
    /// </summary>
    public static class Dbscan
    {
        public const int Noise = -1;

        private const int Unvisited = -2;

        /// <summary>
        /// Returns one label per point: 0..k-1 = cluster id, -1 = noise.
        /// </summary>
        public static int[] Cluster(
            IReadOnlyList<double[]> points,
            double eps,
            int minPts,
            Func<double[], double[], double> distance)
        {
            int n = points.Count;
            var labels = new int[n];
            Array.Fill(labels, Unvisited);

            int clusterId = 0;

            for (int i = 0; i < n; i++)
            {
                if (labels[i] != Unvisited)
                    continue;

                var neighbours = RegionQuery(points, i, eps, distance);

                if (neighbours.Count < minPts)
                {
                    labels[i] = Noise;   // may later become a border point
                    continue;
                }

                // i is a core point: start a new cluster and expand it.
                labels[i] = clusterId;

                var seeds = new List<int>();
                foreach (int q in neighbours)
                {
                    if (q != i)
                        seeds.Add(q);
                }

                for (int k = 0; k < seeds.Count; k++)
                {
                    int j = seeds[k];

                    if (labels[j] == Noise)
                        labels[j] = clusterId;       // border point

                    if (labels[j] != Unvisited)
                        continue;

                    labels[j] = clusterId;

                    var jNeighbours = RegionQuery(points, j, eps, distance);

                    if (jNeighbours.Count >= minPts)
                    {
                        // j is also a core point: its neighbourhood joins the cluster.
                        foreach (int q in jNeighbours)
                        {
                            if (labels[q] == Unvisited || labels[q] == Noise)
                                seeds.Add(q);
                        }
                    }
                }

                clusterId++;
            }

            return labels;
        }

        private static List<int> RegionQuery(
            IReadOnlyList<double[]> points,
            int index,
            double eps,
            Func<double[], double[], double> distance)
        {
            var result = new List<int>();

            for (int j = 0; j < points.Count; j++)
            {
                if (distance(points[index], points[j]) <= eps)
                    result.Add(j);
            }

            return result;
        }

        /// <summary>1 - cosine similarity. 0 = same direction, 1 = unrelated.</summary>
        public static double CosineDistance(double[] a, double[] b)
        {
            double dot = 0, normA = 0, normB = 0;

            for (int i = 0; i < a.Length; i++)
            {
                dot += a[i] * b[i];
                normA += a[i] * a[i];
                normB += b[i] * b[i];
            }

            if (normA <= 0 || normB <= 0)
                return 1.0;

            return 1.0 - dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
        }

        public static double EuclideanDistance(double[] a, double[] b)
        {
            double sum = 0;

            for (int i = 0; i < a.Length; i++)
            {
                double d = a[i] - b[i];
                sum += d * d;
            }

            return Math.Sqrt(sum);
        }
    }
}
