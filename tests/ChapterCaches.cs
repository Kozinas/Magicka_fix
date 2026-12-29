using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

// Exercise the real caches on a stand-alone XNA device without a game loop.
class ChapterCaches : IServiceProvider
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    GraphicsDeviceManager manager;
    Type blur;
    Assembly game;

    public object GetService(Type t) { return t.IsInstanceOfType(manager) ? manager : null; }
    static object Blank(Type t)
    {
        object obj = FormatterServices.GetUninitializedObject(t);
        GC.SuppressFinalize(obj);
        return obj;
    }

    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    static object Field(object obj, string name)
    {
        return obj.GetType().GetField(name, All).GetValue(obj);
    }

    IList Pool { get { return (IList)blur.GetField("mCache", All).GetValue(null); } }
    Effect Take() { return (Effect)blur.GetMethod("GetRadialBlur", All).Invoke(null, null); }
    void Return(Effect fx) { blur.GetMethod("OnRemove", All).Invoke(fx, null); }

    void Cycle(ContentManager content)
    {
        var initialize = blur.GetMethod("InitializeCache", All);
        var play = game.GetType("Magicka.GameLogic.GameStates.PlayState", true);
        byte[] code = play.GetMethod("Initialize", All).GetMethodBody().GetILAsByteArray();
        int found = 0;
        for (int i = 1; i + 4 < code.Length; i++)
            if (code[i] == 0x28 && BitConverter.ToInt32(code, i + 1) == initialize.MetadataToken)
            {
                Check(code[i - 1] == 0x16, "Expected ldc.i4.0 before InitializeCache");
                found++;
            }
        Check(found == 1, "Unexpected number of radial blur cache initializers");
        initialize.Invoke(null, new object[] { content, 0 });
        Check(Pool.Count == 0, "Unexpected eager allocation");
        Effect a = Take(), b = Take();
        Check(a != b && !a.IsDisposed && !b.IsDisposed, "Effect reuse during use");
        a.Parameters["Spread"].SetValue(0.25f);
        b.Parameters["Spread"].SetValue(0.75f);
        Check(a.Parameters["Spread"].GetValueSingle() == 0.25f, "Shared blur parameters");
        var vb = (VertexBuffer)Field(a, "mVertices");
        var ib = (IndexBuffer)Field(a, "mIndices");
        var decl = (VertexDeclaration)Field(a, "mDeclaration");
        Check(!vb.IsDisposed && !ib.IsDisposed && !decl.IsDisposed, "Invalid geometry");
        Return(a);
        Check(a == Take(), "Pool reuse failed");
        Return(a);
        var dispose = blur.GetMethod("DisposeCache", All);
        dispose.Invoke(null, null);
        Check(Pool.Count == 0 && a.IsDisposed && vb.IsDisposed && ib.IsDisposed && decl.IsDisposed,
            "Idle resources retained");
        Check(!b.IsDisposed && !((VertexBuffer)Field(b, "mVertices")).IsDisposed,
            "Disposed a checked-out effect");
        Return(b);
        dispose.Invoke(null, null);
        dispose.Invoke(null, null);
        Check(b.IsDisposed && Pool.Count == 0, "Late return was not released");
    }

    void CheckChapterPools()
    {
        var play = game.GetType("Magicka.GameLogic.GameStates.PlayState", true);
        var cleanup = play.GetMethod("MagickaFixReleaseIdlePools", All);
        var recent = play.GetField("sRecentPlayState", All);
        object current = Blank(play), older = Blank(play);
        recent.SetValue(null, current);
        System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(play.GetMethod("Initialize", All).MethodHandle);
        System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(play.GetMethod("Dispose", All).MethodHandle);
        var pools = new System.Collections.Generic.List<ICollection>();
        string[] names = {
            "Spells.LightningBolt", "Spells.Railgun", "Spells.ArcaneBlast",
            "Spells.ArcaneBlade", "Spells.IceBlade", "Spells.UnderGroundAttack",
            "Entities.SpellMine", "Spells.IceSpikes", "Entities.TeslaField",
            "Entities.Shield", "Entities.Barrier", "Entities.Abilities.SpecialAbilities.WaveEntity",
            "Entities.SprayEntity", "Entities.Dispenser", "Entities.Gib"
        };
        foreach (string name in names)
        {
            Type t = game.GetType("Magicka.GameLogic." + name, true);
            foreach (var f in t.GetFields(All))
            {
                if (!f.IsStatic || !f.Name.EndsWith("Cache", StringComparison.Ordinal) ||
                    !f.FieldType.IsGenericType || f.FieldType.GetGenericArguments()[0] != t) continue;
                var collection = (ICollection)Activator.CreateInstance(f.FieldType);
                var add = f.FieldType.GetMethod("Add") ?? f.FieldType.GetMethod("Enqueue");
                add.Invoke(collection, new object[] { null });
                f.SetValue(null, collection);
                pools.Add(collection);
            }
        }
        Check(pools.Count == names.Length, "Wrong cache coverage");
        var rails = game.GetType("Magicka.GameLogic.Spells.Railgun", true).GetField("sActiveRails", All);
        IList live = (IList)Activator.CreateInstance(rails.FieldType);
        live.Add(null);
        rails.SetValue(null, live);
        cleanup.Invoke(older, null);
        foreach (ICollection list in pools) Check(list.Count == 1, "Older state cleared a new chapter");
        cleanup.Invoke(current, null);
        foreach (ICollection list in pools) Check(list.Count == 0, "Stale chapter entry retained");
        Check(live.Count == 1, "Active list was cleared");
        recent.SetValue(null, null);
    }

    void Run(GraphicsDevice device, string root)
    {
        manager = (GraphicsDeviceManager)Blank(typeof(GraphicsDeviceManager));
        typeof(GraphicsDeviceManager).GetField("device", All).SetValue(manager, device);
        game = Assembly.LoadFrom(Path.GetFullPath("Magicka.exe"));
        var g = game.GetType("Magicka.Game", true);
        object instance = Blank(g);
        g.GetField("mSingelton", All).SetValue(null, instance);
        typeof(Game).GetField("graphicsDeviceService", All).SetValue(instance, manager);
        blur = game.GetType("Magicka.Graphics.Effects.RadialBlur", true);
        using (var main = new ContentManager(this, root))
        using (var level = new ContentManager(this, root))
        {
            typeof(Game).GetField("content", All).SetValue(instance, main);
            for (int i = 0; i < 8; i++) Cycle(level);
            CheckChapterPools();
            Console.WriteLine("Chapter pools OK: first use, independent effects, reuse, disposal and 15 idle caches");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            using (var window = new Form())
            {
                var pp = new PresentationParameters();
                pp.DeviceWindowHandle = window.Handle;
                pp.BackBufferWidth = pp.BackBufferHeight = 64;
                pp.BackBufferFormat = SurfaceFormat.Color;
                pp.IsFullScreen = false;
                using (var device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, DeviceType.Hardware, window.Handle, pp))
                    new ChapterCaches().Run(device, Path.Combine(args[0], "Content"));
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
