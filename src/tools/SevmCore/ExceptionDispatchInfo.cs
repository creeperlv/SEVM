namespace System.Runtime.ExceptionServices
{
    /// <summary>Throws an exception again, with the stack trace of its first `throw`.</summary>
    public sealed class ExceptionDispatchInfo
    {
        private ExceptionDispatchInfo(Exception source) { SourceException = source; }

        public Exception SourceException { get; }

        public static ExceptionDispatchInfo Capture(Exception source)
        {
            if (source == null)
                SevmRuntime.ArgumentNull("source");
            return new ExceptionDispatchInfo(source);
        }

        public void Throw() => Throw(SourceException);

        public static void Throw(Exception source)
        {
            if (source == null)
                SevmRuntime.ArgumentNull("source");
            if (source.Trace == null)
                throw source;
            SevmRuntime.Rethrow(sevmciltcore.Memory.AddressOf(source));
        }
    }
}
