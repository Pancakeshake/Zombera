// Socket id strings authored on piece prefabs; Placement's copy of the convention (PLAN §5.1).
using System;
using System.Globalization;

namespace Zombera.Building
{
    /// <summary>
    /// The socket naming convention. The ten single sockets are aliases of <see cref="BuildSocketIds"/>
    /// so the catalogue and Placement can never disagree; the numbered seat prefix is added here because
    /// Data only owns the single-socket ids.
    /// </summary>
    public static class SocketNaming
    {
        public const string Prefix = "SnapSocket_";

        public const string Left = BuildSocketIds.Left;
        public const string Right = BuildSocketIds.Right;
        public const string Back = BuildSocketIds.Back;
        public const string FrontLeft = BuildSocketIds.FrontLeft;
        public const string FrontRight = BuildSocketIds.FrontRight;
        public const string WallLeft = BuildSocketIds.WallLeft;
        public const string WallRight = BuildSocketIds.WallRight;
        public const string Sink = BuildSocketIds.Sink;
        public const string Top = BuildSocketIds.Top;
        public const string Base = BuildSocketIds.Base;

        /// <summary>Prefix of the numbered seat sockets; seats are 1-based and two-digit padded.</summary>
        public const string SeatPrefix = "SnapSocket_Seat";

        /// <summary>Number of digits in <c>SnapSocket_Seat_01</c> (PLAN §5.1 numbering).</summary>
        public const int SeatNumberDigits = 2;

        /// <summary>Returns <c>SnapSocket_Seat_01</c> for 1, <c>SnapSocket_Seat_04</c> for 4, and so on.</summary>
        public static string Seat(int number)
        {
            if (number < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(number), "Seat numbers are 1-based.");
            }

            return SeatPrefix + "_" + number.ToString("D" + SeatNumberDigits, CultureInfo.InvariantCulture);
        }

        /// <summary>Ordinal prefix test that never mistakes a null name for a socket.</summary>
        public static bool HasPrefix(string socketName, string prefix) =>
            !string.IsNullOrEmpty(socketName)
            && !string.IsNullOrEmpty(prefix)
            && socketName.StartsWith(prefix, StringComparison.Ordinal);
    }
}
