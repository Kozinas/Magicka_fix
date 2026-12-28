using System;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using MagickaFix;

// Exercise the actual patched SDK under CLR 2. No DNS lookup, server or outgoing connection.
class Network
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly object State = new object();
    static int reports;

    static void Assert(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void CheckTimers()
    {
        Assembly sdk = Assembly.LoadFrom("GameSparks.Api.dll");
        Type type = sdk.GetType("GameSparks.Core.GSInstance", true);
        Type defaults = sdk.GetType("GameSparks.Core.GS", true);
        object instance = FormatterServices.GetUninitializedObject(type);
        foreach (string setting in new[] { "RetryBase", "RetryMax", "HandshakeOffset" })
        {
            object value = defaults.GetMethod("get_" + setting, All).Invoke(null, null);
            type.GetMethod("set_" + setting, All).Invoke(instance, new object[] { value });
        }
        var random = new Random(1234);
        type.GetField("_random", All).SetValue(null, new Random(1234));
        var calc = type.GetMethod("CalcNewReconnectionTimeout", All);
        var next = type.GetField("_nextReconnect", All);
        var count = type.GetField("_currAttemptConnection", All);
        for (int i = 1; i <= 10000; i++)
        {
            long before = DateTime.Now.Ticks;
            calc.Invoke(instance, new object[] { i == 1 ? (object)1 : null });
            long after = DateTime.Now.Ticks;
            long value = (long)next.GetValue(instance);
            int ceiling = i >= 5 ? 60000 : 2000 << i;
            long delay = (random.Next(0, ceiling) + 2000) * TimeSpan.TicksPerMillisecond;
            Assert(before + delay <= value && value <= after + delay, "Wrong delay at attempt " + i);
            Assert((int)count.GetValue(instance) == i + 1, "Retry counter stalled");
        }
        Assert(Reconnect.DelayCeiling(60000, 2000, Int32.MaxValue) == 60000, "Large counter");
        Assert(Reconnect.DelayCeiling(9, 3, 1) == 6 && Reconnect.DelayCeiling(9, 3, 2) == 9, "Custom cap");
        Console.WriteLine("PASS: 10,000 SDK timer updates, delay bounds and counter progression");
    }

    public static void Report(Socket socket, object state, SocketAsyncEventArgs e)
    {
        Assert(socket == null && state == State && e.UserToken == null, "Wrong completion state");
        Assert(e.SocketError == SocketError.NoBufferSpaceAvailable, "Wrong socket error");
        reports++;
    }

    delegate bool Attempt(Socket socket, SocketAsyncEventArgs args, Func<Socket, SocketAsyncEventArgs, bool> start);

    static void CheckCallbacks()
    {
        Assembly sockets = Assembly.LoadFrom("GameSparks.dll");
        Type extension = sockets.GetType("SuperSocket.ClientEngine.ConnectAsyncExtension", true);
        var complete = extension.GetMethod("SocketConnectCompleted", All);
        RuntimeHelpers.PrepareMethod(extension.GetMethod("OnGetHostAddresses", All).MethodHandle);
        RuntimeHelpers.PrepareMethod(complete.MethodHandle);
        RuntimeHelpers.PrepareMethod(typeof(Reconnect).GetMethod("Connect").MethodHandle);

        var stateType = extension.GetNestedType("DnsConnectState", All);
        var state = Activator.CreateInstance(stateType, true);
        var callback = stateType.GetProperty("Callback", All);
        callback.SetValue(state, Delegate.CreateDelegate(callback.PropertyType, typeof(Network).GetMethod("Report")), null);
        stateType.GetProperty("State", All).SetValue(state, State, null);
        var attempt = (Attempt)Delegate.CreateDelegate(typeof(Attempt), typeof(Reconnect).GetMethod("TryConnect", All));
        using (var args = new SocketAsyncEventArgs())
        using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
        {
            args.UserToken = state;
            Assert(attempt(socket, args, delegate { return true; }), "Pending result changed");
            Assert(!attempt(socket, args, delegate { return false; }), "Synchronous result changed");
            bool propagated = false;
            try { attempt(socket, args, delegate { throw new SocketException(10013); }); }
            catch (SocketException e) { propagated = e.ErrorCode == 10013; }
            Assert(propagated, "Unrelated socket error suppressed");

            bool pending = attempt(socket, args, delegate { throw new SocketException(10055); });
            if (!pending) complete.Invoke(null, new object[] { socket, args });
            Assert(!pending && reports == 1, "Expected one 10055 completion");
            bool closed = false;
            try { socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Type); }
            catch (ObjectDisposedException) { closed = true; }
            Assert(closed, "Failed socket left open");
        }
        Console.WriteLine("PASS: simulated 10055, single SDK completion, socket cleanup and unrelated errors");
    }

    static int Main()
    {
        try { CheckTimers(); CheckCallbacks(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
