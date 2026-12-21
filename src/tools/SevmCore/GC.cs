using sevmciltcore;

namespace System
{
    /// <summary>The garbage collector. In a program without it, Collect does nothing and the numbers are 0.</summary>
    public static class GC
    {
        [SevmIntrinsic] public static extern void Collect();
        [SevmIntrinsic] private static extern long Info(long what);

        /// <summary>Bytes in objects that are not released yet.</summary>
        public static long GetTotalMemory(bool forceFullCollection)
        {
            if (forceFullCollection)
                Collect();
            return Info(1);
        }

        /// <summary>There is only generation 0.</summary>
        public static int CollectionCount(int generation) => generation == 0 ? (int)Info(3) : 0;
    }
}
