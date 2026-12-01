using System;

namespace ZsyncUnity
{
    internal static class ZsyncUtil
    {
        public static bool SequenceEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }

            for (var i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
        }

        public static bool HasScheme(string value)
        {
            return value != null && value.IndexOf("://", StringComparison.Ordinal) > 0;
        }

        public static bool IsHttpUrl(string value)
        {
            return value != null &&
                   (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    value.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsControlUrl(string value)
        {
            if (value == null)
            {
                return false;
            }

            var query = value.IndexOf('?');
            var path = query >= 0 ? value.Substring(0, query) : value;
            return path.EndsWith(".zsync", StringComparison.OrdinalIgnoreCase);
        }

        public static string ControlUrlFor(string remoteUrl)
        {
            if (IsControlUrl(remoteUrl))
            {
                return remoteUrl;
            }

            var query = remoteUrl.IndexOf('?');
            if (query < 0)
            {
                return remoteUrl + ".zsync";
            }

            return remoteUrl.Substring(0, query) + ".zsync" + remoteUrl.Substring(query);
        }

        public static string ResolveUrl(string baseUrl, string relativeUrl)
        {
            if (HasScheme(relativeUrl))
            {
                return relativeUrl;
            }

            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) ||
                !Uri.TryCreate(baseUri, relativeUrl, out var resolved))
            {
                throw new ZsyncProtocolException("Unable to resolve the zsync URL: " + relativeUrl);
            }

            return resolved.AbsoluteUri;
        }
    }
}
