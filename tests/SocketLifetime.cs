using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;

// The local peer sends FIN immediately after accepting TCP. This reaches the real
// SDK setup failure path without a remote service, DNS, or a test certificate.
class SocketLifetime
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Type Session = Assembly.LoadFrom("GameSparks.dll")
        .GetType("SuperSocket.ClientEngine.SslStreamTcpSession", true);
    static readonly Type Client = Session.BaseType.BaseType;
    static readonly PropertyInfo Current = Client.GetProperty("Client", All);
    static readonly MethodInfo ProcessConnect = Session.BaseType.GetMethod("ProcessConnect", All);
    static int errors, closed;
    static Socket replacement;

    static void Assert(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Error(object sender, EventArgs e)
    {
        errors++;
        Assert(Current.GetValue(sender, null) == null, "Failed socket still attached during error notification");
        // Model a caller replacing the connection from inside the callback.
        if (replacement != null) Current.SetValue(sender, replacement, null);
    }

    static void Closed(object sender, EventArgs e) { closed++; }

    static void Subscribe(object session, string name)
    {
        var evt = Client.GetEvent(name, All);
        var method = typeof(SocketLifetime).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
        var handler = Delegate.CreateDelegate(evt.EventHandlerType, method);
        evt.GetAddMethod(true).Invoke(session, new object[] { handler });
    }

    static Socket NewSocket()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.SendTimeout = socket.ReceiveTimeout = 3000;
        return socket;
    }

    static void FailOnce(TcpListener listener)
    {
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        var session = Activator.CreateInstance(Session, All, null, new object[] { endpoint }, null);
        Subscribe(session, "Error");
        Subscribe(session, "Closed");
        using (var socket = NewSocket())
        using (var args = new SocketAsyncEventArgs())
        {
            socket.Connect(endpoint);
            using (var peer = listener.AcceptSocket())
            {
                peer.Shutdown(SocketShutdown.Send);
                Assert(socket.Poll(3000000, SelectMode.SelectRead), "Timed out waiting for peer shutdown");
                int before = errors;
                ProcessConnect.Invoke(session, new object[] { socket, null, args });
                Assert(errors == before + 1 && closed == 0, "Unexpected SDK callback count");
                Assert(Current.GetValue(session, null) == replacement, "Wrong socket after error callback");
                bool disposed = false;
                try { socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Type); }
                catch (ObjectDisposedException) { disposed = true; }
                // Check before the test's using block can release the socket.
                Assert(disposed, "SDK did not dispose the failed socket");
            }
        }
    }

    static void Check()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            for (int i = 0; i < 64; i++) FailOnce(listener);
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            using (var other = NewSocket())
            {
                other.Connect(endpoint);
                using (var peer = listener.AcceptSocket())
                {
                    peer.ReceiveTimeout = 3000;
                    replacement = other;
                    FailOnce(listener);
                    byte[] data = new byte[1];
                    Assert(other.Send(new byte[] { 42 }) == 1 && peer.Receive(data) == 1 && data[0] == 42,
                        "Replacement socket no longer works");
                }
            }
            foreach (var connection in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
                Assert(!endpoint.Equals(connection.RemoteEndPoint) || connection.State != TcpState.CloseWait,
                    "Loopback socket left in CLOSE_WAIT");
            Console.WriteLine("PASS: 65 failed connections, no retained sockets, replacement still usable");
        }
        finally { listener.Stop(); }
    }

    static int Main()
    {
        try { Check(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
