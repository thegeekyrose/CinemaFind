namespace CinemaFind.Algorithms
{
    /// <summary>
    /// Result of a linear scan: the matching elements plus the number of
    /// element tests that were performed (useful for complexity analysis).
    /// </summary>
    public sealed class LinearSearchResult<T>
    {
        public List<T> Matches { get; } = new();

        /// <summary>How many elements were examined (always n for a full scan).</summary>
        public int Comparisons { get; set; }
    }

    /// <summary>
    /// Linear (sequential) search, O(n): every element is examined once,
    /// in order, and tested against a predicate.
    /// </summary>
    public static class LinearSearch
    {
        /// <summary>Returns every element that satisfies the predicate.</summary>
        public static LinearSearchResult<T> Search<T>(
            IReadOnlyList<T> items,
            Func<T, bool> predicate)
        {
            var result = new LinearSearchResult<T>();

            for (int i = 0; i < items.Count; i++)
            {
                result.Comparisons++;

                if (predicate(items[i]))
                {
                    result.Matches.Add(items[i]);
                }
            }

            return result;
        }

        /// <summary>Returns the index of the first matching element, or -1.</summary>
        public static int IndexOf<T>(
            IReadOnlyList<T> items,
            Func<T, bool> predicate)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (predicate(items[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>Case-insensitive "contains" test used by the text search.</summary>
        public static bool ContainsIgnoreCase(string? text, string term)
        {
            return !string.IsNullOrEmpty(text) &&
                   text.Contains(term, StringComparison.OrdinalIgnoreCase);
        }
    }
}
