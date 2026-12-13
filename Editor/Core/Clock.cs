using System;

namespace Tandem
{
    internal static class Clock
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static double Now
        {
            get { return (DateTime.UtcNow - Epoch).TotalSeconds; }
        }

        public static double FromUtc(DateTime utc)
        {
            return (utc - Epoch).TotalSeconds;
        }
    }
}
