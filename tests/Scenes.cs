using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

// Real level readers and XNA resources, without a game loop, Steam or a player profile.
class Scenes : IServiceProvider
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    GraphicsDeviceManager manager;

    public object GetService(Type type)
    {
        return type.IsInstanceOfType(manager) ? manager : null;
    }

    static object Blank(Type type)
    {
        object value = FormatterServices.GetUninitializedObject(type);
        GC.SuppressFinalize(value);
        return value;
    }

    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }

    static WeakReference Cycle(ContentManager first, ContentManager second,
                               List<IDisposable> tracked, string path)
    {
        var level = first.Load<object>(path);
        Assert(ReferenceEquals(level, second.Load<object>(path)), "Expected a shared level");
        int loaded = tracked.Count;
        Effect effect = tracked.Find(delegate(IDisposable item) { return item is Effect; }) as Effect;
        Assert(effect != null && !effect.IsDisposed, "No live effect");
        first.Unload();
        Assert(tracked.Count == loaded && !effect.IsDisposed, "Released assets still in use");
        Assert(effect.Techniques.Count > 0, "Shared effect lost its techniques");
        second.Unload();
        Assert(effect.IsDisposed && tracked.Count == 0, "Stale resources after the last owner unloaded");
        return new WeakReference(level);
    }

    // Keep a plain XNA model and a skinned model across a real level unload.
    // Effects on ordinary models can still be in use by the renderer.
    static WeakReference[] Highlands(ContentManager scene, ContentManager other,
                                      List<IDisposable> tracked, MethodInfo reset, string root)
    {
        string village = Path.Combine(root, @"Levels\Highlands\hl_s5BF");
        string plain = Path.Combine(root, @"Models\Characters\gib_generic01");
        string animated = Path.Combine(root, @"Models\Characters\Human\villager_male01_0");
        reset.Invoke(null, null);
        scene.Load<object>(Path.Combine(root, @"Levels\Highlands\hl_s4"));
        scene.Unload();
        Assert(tracked.Count == 0, "Ruins left stale resources");
        reset.Invoke(null, null);
        scene.Load<object>(village);
        var model = (Model)scene.Load<object>(plain);
        object character = scene.Load<object>(animated);
        Assert(ReferenceEquals(model, other.Load<object>(plain)), "Plain model cache miss");
        Assert(ReferenceEquals(character, other.Load<object>(animated)), "Character cache miss");
        var mesh = model.Meshes[0];
        var effect = mesh.MeshParts[0].Effect;
        Effect skinned = tracked.Find(delegate(IDisposable item)
        {
            return item.GetType().FullName == "XNAnimation.Effects.SkinnedModelBasicEffect";
        }) as Effect;
        Assert(skinned != null && tracked.Contains(effect), "Missing mesh effects");
        scene.Unload();
        Assert(tracked.Contains(effect) && tracked.Contains(skinned) && !effect.IsDisposed &&
               !skinned.IsDisposed && !mesh.VertexBuffer.IsDisposed && !mesh.IndexBuffer.IsDisposed,
               "First owner invalidated shared meshes");
        Assert(skinned.Techniques.Count > 0 && effect.Techniques.Count > 0, "Shared effects unavailable");
        other.Unload();
        Assert(skinned.IsDisposed && tracked.Count == 0, "Model tracking leak after last owner");
        Assert(!effect.IsDisposed && !mesh.VertexBuffer.IsDisposed, "Disposed a borrowed model");
        reset.Invoke(null, null);
        return new WeakReference[] { new WeakReference(model), new WeakReference(character),
            new WeakReference(effect), new WeakReference(mesh.VertexBuffer), new WeakReference(skinned) };
    }

    static void CheckFallback(GraphicsDevice device, ContentManager owner, List<IDisposable> tracked)
    {
        // Simulate a reader that failed after registering its first resource.
        object record, pending = null;
        var add = MagickaFix.Runtime.RecordAsset(owner, out record);
        using (var borrowed = new BasicEffect(device, null))
        {
            add(borrowed);
            MagickaFix.Runtime.ReleaseAsset(new object(), record, ref pending);
            MagickaFix.Runtime.FinishUnload(owner, ref pending);
            Assert(tracked.Contains(borrowed) && !borrowed.IsDisposed, "Removed an unfamiliar asset");
        }
        MagickaFix.Runtime.FinishUnload(owner, ref pending);
        Assert(tracked.Count == 0, "Disposed test resource retained");
    }

    void Test(GraphicsDevice device, string gamePath)
    {
        manager = (GraphicsDeviceManager)Blank(typeof(GraphicsDeviceManager));
        typeof(GraphicsDeviceManager).GetField("device", All).SetValue(manager, device);
        Assembly game = Assembly.LoadFrom(Path.GetFullPath("Magicka.exe"));
        Type render = Assembly.LoadFrom(Path.GetFullPath("PolygonHead.dll")).GetType("PolygonHead.RenderManager", true);
        object singleton = render.GetProperty("Instance").GetValue(null, null);
        render.GetField("mDevice", All).SetValue(singleton, device);
        Type settings = game.GetType("Magicka.GlobalSettings", true);
        settings.GetField("mSingelton", All).SetValue(null, Blank(settings));
        Type shared = game.GetType("Magicka.SharedContentManager", true);
        MethodInfo reset = game.GetType("Magicka.Levels.AnimatedLevelPart", true).GetMethod("ClearHandles", All);
        string root = Path.Combine(gamePath, "content");
        using (EffectPool pool = new EffectPool())
        {
            FieldInfo dummy = render.GetField("mGlobalDummy", All);
            using (Effect global = (Effect)Activator.CreateInstance(dummy.FieldType, All,
                null, new object[] { device, pool }, null))
            using (ContentManager first = (ContentManager)Activator.CreateInstance(shared, All, null, new object[] { this }, null))
            using (ContentManager second = (ContentManager)Activator.CreateInstance(shared, All, null, new object[] { this }, null))
            {
                dummy.SetValue(singleton, global);
                var common = (ContentManager)shared.GetField("sCommon", All).GetValue(null);
                common.RootDirectory = root;
                var tracked = (List<IDisposable>)typeof(ContentManager).GetField("disposableAssets", All).GetValue(common);
                WeakReference old = null;
                for (int i = 0; i < 4; i++)
                {
                    // The game's loader clears these static handles before reading a new level.
                    reset.Invoke(null, null);
                    string path = Path.Combine(root, @"Levels\Havindr\havindr_s" + (i % 2 == 0 ? "6" : "2"));
                    WeakReference current = Cycle(first, second, tracked, path);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    Assert(old == null || !old.IsAlive, "The previous level is still rooted");
                    old = current;
                }
                reset.Invoke(null, null);
                CheckFallback(device, common, tracked);
                var animation = Assembly.LoadFrom(Path.GetFullPath("XNAnimation.dll"))
                    .GetType("XNAnimation.Effects.SkinnedModelBasicEffect", true);
                animation.GetField("DefaultEffectPool", All).SetValue(null, pool);
                for (int i = 0; i < 4; i++)
                {
                    var oldMeshes = Highlands(first, second, tracked, reset, root);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    foreach (var weak in oldMeshes) Assert(!weak.IsAlive, "A released model is still rooted");
                }
            }
        }
        Console.WriteLine("Scenes OK: Havindr and Highlands ownership, mesh release, fallback and collection");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            using (Form form = new Form())
            {
                var pp = new PresentationParameters();
                pp.IsFullScreen = false;
                pp.DeviceWindowHandle = form.Handle;
                pp.BackBufferWidth = pp.BackBufferHeight = 64;
                pp.BackBufferFormat = SurfaceFormat.Color;
                using (var device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, DeviceType.Hardware, form.Handle, pp))
                    new Scenes().Test(device, args[0]);
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
