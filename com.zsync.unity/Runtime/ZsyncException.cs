using System;

namespace ZsyncUnity
{
    public class ZsyncException : Exception
    {
        public ZsyncException(string message) : base(message)
        {
        }

        public ZsyncException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }

    public sealed class ZsyncProtocolException : ZsyncException
    {
        public ZsyncProtocolException(string message) : base(message)
        {
        }
    }

    public sealed class ZsyncChecksumException : ZsyncException
    {
        public ZsyncChecksumException(string message) : base(message)
        {
        }
    }

    public sealed class ZsyncHttpException : ZsyncException
    {
        public ZsyncHttpException(string message, long statusCode, bool transient) : base(message)
        {
            StatusCode = statusCode;
            IsTransient = transient;
        }

        public long StatusCode { get; private set; }
        public bool IsTransient { get; private set; }
    }

    internal sealed class ZsyncTransientException : ZsyncException
    {
        public ZsyncTransientException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
