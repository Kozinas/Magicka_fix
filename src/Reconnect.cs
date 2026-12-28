using System;
using System.Net.Sockets;

namespace MagickaFix
{
    public static class Reconnect
    {
        // GameSparks still draws a random delay and adds its handshake offset.
        // Cap before narrowing to Int32. With a 2000 ms base, attempt 21 overflows Int32.
        public static int DelayCeiling(int maximum, int initial, int attempt)
        {
            if (maximum <= 0 || initial <= 0) throw new ArgumentOutOfRangeException();
            if (attempt >= 31) return maximum;
            long scaled = (long)initial << Math.Max(0, attempt);
            return (int)Math.Min(maximum, scaled);
        }

        private static readonly Func<Socket, SocketAsyncEventArgs, bool> Start =
            delegate(Socket socket, SocketAsyncEventArgs args) { return socket.ConnectAsync(args); };

        public static bool Connect(Socket socket, SocketAsyncEventArgs args)
        {
            return TryConnect(socket, args, Start);
        }

        // Only the two DNS callbacks that already handle synchronous completion use this.
        // When bind fails before an operation starts, there will be no completion event.
        private static bool TryConnect(Socket socket, SocketAsyncEventArgs args,
            Func<Socket, SocketAsyncEventArgs, bool> start)
        {
            try
            {
                return start(socket, args);
            }
            catch (SocketException e)
            {
                if (e.SocketErrorCode != SocketError.NoBufferSpaceAvailable) throw;
                args.SocketError = e.SocketErrorCode;
                socket.Close();
                return false;
            }
        }
    }
}
