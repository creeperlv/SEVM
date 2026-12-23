namespace System
{
    /// <summary>The same numbers as in .NET for the same seed. There is no constructor without a seed,
    /// because SevmCore has no clock: use Environment.TickCount of Sevm.Net.Standard. Not for secrets.</summary>
    public class Random
    {
        private readonly int[] state = new int[56];
        private int next, nextp = 21;

        public Random(int Seed)
        {
            int j = 161803398 - (Seed == Int32.MinValue ? Int32.MaxValue : Seed < 0 ? -Seed : Seed), k = 1, at = 0;
            state[55] = j;
            for (int i = 1; i < 55; i++)
            {
                at += 21;
                if (at >= 55)
                    at -= 55;
                state[at] = k;
                k = j - k;
                if (k < 0)
                    k += Int32.MaxValue;
                j = state[at];
            }
            for (int round = 0; round < 4; round++)
            {
                for (int i = 1; i < 56; i++)
                {
                    int n = i + 30;
                    if (n >= 55)
                        n -= 55;
                    state[i] -= state[1 + n];
                    if (state[i] < 0)
                        state[i] += Int32.MaxValue;
                }
            }
        }

        private int InternalSample()
        {
            if (++next >= 56)
                next = 1;
            if (++nextp >= 56)
                nextp = 1;
            int result = state[next] - state[nextp];
            if (result == Int32.MaxValue)
                result--;
            if (result < 0)
                result += Int32.MaxValue;
            state[next] = result;
            return result;
        }

        public virtual double NextDouble() => InternalSample() * (1.0 / Int32.MaxValue);
        public virtual int Next() => InternalSample();

        public virtual int Next(int maxValue)
        {
            if (maxValue < 0)
                SevmRuntime.ArgumentOutOfRange("maxValue");
            return (int)(InternalSample() * (1.0 / Int32.MaxValue) * maxValue);
        }

        public virtual int Next(int minValue, int maxValue)
        {
            if (minValue > maxValue)
                SevmRuntime.ArgumentOutOfRange("minValue");
            long range = (long)maxValue - minValue;
            if (range <= Int32.MaxValue)
                return (int)(InternalSample() * (1.0 / Int32.MaxValue) * range) + minValue;
            int result = InternalSample();
            if (InternalSample() % 2 == 0)
                result = -result;
            double d = result;
            d += Int32.MaxValue - 1;
            d /= 2u * Int32.MaxValue - 1;
            return (int)((long)(d * range) + minValue);
        }

        public virtual void NextBytes(byte[] buffer)
        {
            if (buffer == null)
                SevmRuntime.ArgumentNull("buffer");
            for (int i = 0; i < buffer.Length; i++)
                buffer[i] = (byte)InternalSample();
        }
    }
}
