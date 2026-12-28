using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;

// Exercise the real empty-queue wait with blank objects, without Steam or a peer.
class ClientSync
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static object Blank(Type type)
    {
        object value = FormatterServices.GetUninitializedObject(type);
        GC.SuppressFinalize(value);
        return value;
    }

    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }

    static int Main(string[] args)
    {
        try
        {
            Assembly game = Assembly.LoadFrom(Path.GetFullPath("Magicka.exe"));
            Type client = game.GetType("Magicka.Network.NetworkClient", true);
            Type net = game.GetType("Magicka.Network.NetworkManager", true);
            Type host = game.GetType("Magicka.Game", true);
            object manager = Blank(net);
            net.GetField("sSingelton", All).SetValue(null, manager);
            FieldInfo active = net.GetField("mInterface", All);
            FieldInfo disposed = client.GetField("magickaFixDisposed", All);
            FieldInfo ending = host.GetField("magickaFixEnding", All);
            MethodInfo sync = client.GetMethod("Sync", All);
            bool baseline = args.Length == 1 && args[0] == "baseline";
            if (!baseline)
            {
                Assert(disposed != null && ending != null, "Missing cancellation fields");
                // Check the rewritten branch targets and call signatures with the real x86 JIT.
                foreach (string name in new[] { "OnConnectToServer", "EndSession", "EndSessionPopPreviousMenus" })
                    System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(net.GetMethod(name, All).MethodHandle);
                System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(client.GetMethod("Dispose", All).MethodHandle);
                System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(host.GetMethod("EndRun", All).MethodHandle);
                Type tome = game.GetType("Magicka.GameLogic.UI.Tome", true);
                object book = Blank(tome);
                MethodInfo previous = tome.GetMethod("get_PreviousMenu", All);
                foreach (int index in new[] { -1, 0 })
                {
                    tome.GetField("mMenuStackPosition", All).SetValue(book, index);
                    Assert(previous.Invoke(book, null) == null, "Empty menu stack unexpectedly has a parent");
                }
            }
            foreach (string action in new[] { "replacement", "disposal", "shutdown" })
            {
                object session = Blank(client);
                active.SetValue(manager, session);
                client.GetField("mSyncPoints", All).SetValue(session, new Queue<uint>());
                Exception failure = null;
                using (ManualResetEvent entered = new ManualResetEvent(false))
                {
                    Thread thread = new Thread(delegate()
                    {
                        try { entered.Set(); sync.Invoke(session, null); }
                        catch (Exception e) { failure = e; }
                    });
                    thread.IsBackground = true;
                    thread.Start();
                    Assert(entered.WaitOne(3000, false), "Worker did not start");
                    for (int i = 0; i < 100 && thread.IsAlive &&
                        (thread.ThreadState & ThreadState.WaitSleepJoin) == 0; i++) Thread.Sleep(10);
                    Assert(!thread.Join(150), "Active client did not wait: " + failure);
                    if (action == "replacement") active.SetValue(manager, Blank(client));
                    if (action == "disposal") disposed.SetValue(session, true);
                    if (action == "shutdown") ending.SetValue(null, true);
                    bool completed = thread.Join(1000);
                    if (failure != null) throw failure;
                    if (baseline)
                    {
                        Assert(!completed, "Baseline already cancels the wait");
                        Console.WriteLine("Baseline: client still waiting a second after replacement");
                        return 0;
                    }
                    Assert(completed, "Sync remained blocked after " + action);
                    Console.WriteLine("Sync OK: active wait preserved, cancelled on " + action);
                }
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
