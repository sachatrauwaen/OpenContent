namespace Satrabel.OpenContent.Components.Lucene
{
    public sealed class PaginationLimits
    {
        public int MinPageSize { get; }
        public int MaxPageSize { get; }
        public int MinPageIndex { get; }
        public int MaxPageIndex { get; }

        private PaginationLimits(int minPageSize, int maxPageSize, int minPageIndex, int maxPageIndex)
        {
            MinPageSize = minPageSize;
            MaxPageSize = maxPageSize;
            MinPageIndex = minPageIndex;
            MaxPageIndex = maxPageIndex;
        }

        public static PaginationLimits Client { get; } = new PaginationLimits(1, 100, 0, 1000);

        public static PaginationLimits Export { get; } = new PaginationLimits(1, 100000, 0, 0);
    }
}