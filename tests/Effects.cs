using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Xna.Framework.Graphics;

// A standalone x86 XNA test. No game executable, save files or network are used.
class Effects
{
    sealed class Copy : Effect
    {
        public Copy(GraphicsDevice device, Effect original) : base(device, original) { }
    }

    static readonly string[] Types = {
        "XNAnimation.Effects.SkinnedModelBasicEffect",
        "PolygonHead.Effects.RenderDeferredEffect",
        "PolygonHead.Effects.SkinnedModelDeferredEffect",
        "PolygonHead.Effects.SkinnedModelDeferredNormalMappedEffect"
    };

    static Type FromGame(string name)
    {
        string file = name.Split('.')[0] + ".dll";
        return Assembly.LoadFrom(Path.GetFullPath(file)).GetType(name, true);
    }

    static long Memory(bool addressSpace)
    {
        using (Process process = Process.GetCurrentProcess())
            return addressSpace ? process.VirtualMemorySize64 : process.PrivateMemorySize64;
    }

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void CheckPair(Effect a, Effect b)
    {
        Assert(a.Parameters.Count == b.Parameters.Count && a.Parameters.Count > 0, "Parameter count");
        Assert(a.Techniques.Count == b.Techniques.Count && a.Techniques.Count > 0, "Technique count");
        foreach (EffectParameter p in a.Parameters)
        {
            if (p.ParameterType != EffectParameterType.Single || p.ParameterClass != EffectParameterClass.Scalar ||
                p.Elements.Count != 0) continue;
            EffectParameter other = b.Parameters[p.Name];
            float initial = other.GetValueSingle();
            float value = initial == 1.0f ? 2.0f : 1.0f;
            p.SetValue(value);
            if (p.GetValueSingle() == value && initial == other.GetValueSingle()) return;
            // A value declared as shared can intentionally be shared through EffectPool.
            p.SetValue(initial);
        }
        throw new Exception("No independent scalar parameter in " + a.GetType());
    }

    static void Benchmark(GraphicsDevice device, string mode, int count)
    {
        bool raw = mode == "raw" || mode == "clone";
        Assert(raw || mode == "game", "Expected raw, clone or game");
        List<byte[]> codes = new List<byte[]>();
        List<Type> types = new List<Type>();
        foreach (string name in Types)
        {
            types.Add(FromGame(name));
            string[] variants = name.EndsWith(".RenderDeferredEffect")
                ? new string[] { "WOVTCode", "WVTCode" } : new string[] { "Code" };
            foreach (string suffix in variants)
                codes.Add((byte[])FromGame(name + suffix).GetField("CODE").GetValue(null));
        }

        if (!raw)
        {
            Type rm = FromGame("PolygonHead.RenderManager");
            object manager = rm.GetProperty("Instance").GetValue(null, null);
            rm.GetField("mDevice", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(manager, device);
        }

        int width = raw ? codes.Count : types.Count;
        Effect[] templates = new Effect[width];
        Effect[,] batch = new Effect[count, width];
        GC.Collect();
        GC.WaitForPendingFinalizers();
        long start = Memory(false), address = Memory(true);
        Stopwatch timer = Stopwatch.StartNew();
        for (int i = 0; i < count; ++i)
        for (int j = 0; j < width; ++j)
        {
            if (!raw)
                batch[i, j] = (Effect)Activator.CreateInstance(types[j], new object[] { device, null });
            else if (mode == "raw")
                batch[i, j] = new Effect(device, codes[j],
                    j == 0 || j == 3 ? CompilerOptions.None : CompilerOptions.NotCloneable, null);
            else
            {
                if (templates[j] == null)
                    templates[j] = new Effect(device, codes[j], CompilerOptions.None, null);
                batch[i, j] = new Copy(device, templates[j]);
            }
        }
        timer.Stop();
        Console.WriteLine("{0} x{1}: {2} ms, private delta {3:F1} MiB, virtual delta {4:F1} MiB",
            mode, count * width, timer.ElapsedMilliseconds,
            (Memory(false) - start) / 1048576.0, (Memory(true) - address) / 1048576.0);

        for (int j = 0; j < width; ++j)
        {
            CheckPair(batch[0, j], batch[1, j]);
            batch[0, j].Dispose();
            CheckPair(batch[1, j], batch[2, j]);
            for (int i = 1; i < count; ++i) batch[i, j].Dispose();
            if (templates[j] != null) templates[j].Dispose();
        }
        Console.WriteLine("Independent parameters and lifetime OK");
        if (!raw && File.Exists("MagickaFix.dll"))
        {
            Type runtime = Assembly.LoadFrom(Path.GetFullPath("MagickaFix.dll")).GetType("MagickaFix.Runtime", true);
            MethodInfo get = runtime.GetMethod("GetTemplate");
            object[] key = { device, codes[0], CompilerOptions.None, null };
            Effect cached = (Effect)get.Invoke(null, key);
            Assert(!cached.IsDisposed && get.Invoke(null, key) == cached, "Cache miss");
            Effect pooled;
            using (EffectPool pool = new EffectPool())
            {
                key[3] = pool;
                pooled = (Effect)get.Invoke(null, key);
                Assert(pooled != cached && get.Invoke(null, key) == pooled, "Pool mismatch");
                using (Copy copy = new Copy(device, pooled))
                    Assert(copy.Parameters.Count == cached.Parameters.Count, "Pool clone");
            }
            Assert(pooled.IsDisposed && !cached.IsDisposed, "Pool cleanup");
            Console.WriteLine("Effect pool isolation and cleanup OK");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            using (Form owner = new Form())
            {
                PresentationParameters pp = new PresentationParameters();
                pp.IsFullScreen = false;
                pp.BackBufferWidth = pp.BackBufferHeight = 64;
                pp.BackBufferFormat = SurfaceFormat.Color;
                pp.DeviceWindowHandle = owner.Handle;
                using (GraphicsDevice device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter,
                    DeviceType.Hardware, owner.Handle, pp))
                    Benchmark(device, args[0], Int32.Parse(args[1]));
                if (File.Exists("MagickaFix.dll") && args[0] == "game")
                {
                    Type runtime = Assembly.LoadFrom(Path.GetFullPath("MagickaFix.dll")).GetType("MagickaFix.Runtime", true);
                    object cache = runtime.GetField("templates", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                    Assert(((System.Collections.ICollection)cache).Count == 0, "Device templates leaked");
                    Console.WriteLine("Device cleanup OK");
                }
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
