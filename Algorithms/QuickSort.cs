using CinemaFind.Models;

namespace CinemaFind.Algorithms
{
    /// <summary>
    /// Quick Sort implementation (in place, not stable).
    /// Average O(n log n). Uses a median-of-three pivot so that already
    /// sorted input does not trigger the O(n^2) worst case, and always
    /// recurses into the smaller partition so the stack depth is O(log n).
    /// </summary>
    public static class QuickSort
    {
        /// <summary>Sorts any list using the supplied comparison.</summary>
        public static void Sort<T>(List<T> items, Comparison<T> comparison)
        {
            if (items == null || items.Count <= 1)
                return;

            Sort(items, 0, items.Count - 1, comparison);
        }

        /// <summary>Backwards-compatible overload: sort films by title (A-Z).</summary>
        public static void Sort(List<Film> films)
        {
            Sort(films, (a, b) =>
                string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
        }

        private static void Sort<T>(
            List<T> items,
            int low,
            int high,
            Comparison<T> comparison)
        {
            while (low < high)
            {
                int pivotIndex = Partition(items, low, high, comparison);

                // Recurse into the smaller side, loop on the larger one.
                if (pivotIndex - low < high - pivotIndex)
                {
                    Sort(items, low, pivotIndex - 1, comparison);
                    low = pivotIndex + 1;
                }
                else
                {
                    Sort(items, pivotIndex + 1, high, comparison);
                    high = pivotIndex - 1;
                }
            }
        }

        private static int Partition<T>(
            List<T> items,
            int low,
            int high,
            Comparison<T> comparison)
        {
            // Median-of-three: afterwards the median value sits at 'high'.
            int mid = low + (high - low) / 2;

            if (comparison(items[mid], items[low]) < 0)
                Swap(items, mid, low);

            if (comparison(items[high], items[low]) < 0)
                Swap(items, high, low);

            if (comparison(items[mid], items[high]) < 0)
                Swap(items, mid, high);

            T pivot = items[high];
            int i = low - 1;

            for (int j = low; j < high; j++)
            {
                if (comparison(items[j], pivot) <= 0)
                {
                    i++;
                    Swap(items, i, j);
                }
            }

            Swap(items, i + 1, high);

            return i + 1;
        }

        private static void Swap<T>(List<T> items, int a, int b)
        {
            if (a == b)
                return;

            (items[a], items[b]) = (items[b], items[a]);
        }
    }
}
